using BettingService.Data;
using BettingService.Entities;
using BettingService.Models.Responses;
using Cog.Domain.Common;
using Cog.ServiceDefaults.Security;
using Microsoft.EntityFrameworkCore;

namespace BettingService.Services;

public interface IAgentReportService
{
    /// <summary>
    /// What each player won or lost per day, from <paramref name="from"/> (inclusive) to
    /// <paramref name="to"/> (exclusive), days counted in <paramref name="timeZone"/> (IANA).
    /// <paramref name="agentId"/> narrows it to one agent's own players; without it an agent sees
    /// its whole subtree.
    /// </summary>
    Task<Result<WeeklyFiguresResponse>> GetWeeklyFiguresAsync(
        int? agentId, DateTimeOffset from, DateTimeOffset to, string timeZone, CancellationToken ct);
}

/// <summary>
/// The agent reports betting-service answers from its own wagers (the legacy agent menu). Who
/// may see which agent comes from accounts-service, as for every wager list.
/// </summary>
public sealed class AgentReportService(
    BettingDbContext db,
    ICurrentPrincipalAccessor principalAccessor,
    IBettingAccessService access,
    ILogger<AgentReportService> logger) : IAgentReportService
{
    /// <summary>The longest period one report covers: a month, as the legacy reports allow.</summary>
    public const int MaxDays = 31;

    private static readonly WagerStatus[] Settled = [WagerStatus.Won, WagerStatus.Lost, WagerStatus.Push, WagerStatus.NoAction];

    public async Task<Result<WeeklyFiguresResponse>> GetWeeklyFiguresAsync(
        int? agentId, DateTimeOffset from, DateTimeOffset to, string timeZone, CancellationToken ct)
    {
        if (to <= from)
            return Fail<WeeklyFiguresResponse>("VALIDATION", "'to' must be after 'from'.");
        if (to - from > TimeSpan.FromDays(MaxDays))
            return Fail<WeeklyFiguresResponse>("VALIDATION", $"A report covers at most {MaxDays} days.");
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(timeZone, out var zone))
            return Fail<WeeklyFiguresResponse>("VALIDATION", $"Unknown time zone '{timeZone}'.");

        var scope = await access.GetScopeAsync(principalAccessor.Current, ct);
        if (scope.IsUnavailable)
            return Fail<WeeklyFiguresResponse>("ACCOUNTS_UNAVAILABLE", "Accounts are unavailable; try again shortly.");

        var wagers = db.Wagers.AsNoTracking();
        if (agentId is { } requested)
        {
            if (!scope.CanViewAgentWagers(requested))
                return Fail<WeeklyFiguresResponse>("FORBIDDEN", "You may not view this agent's figures.");
            wagers = wagers.Where(w => w.AgentId == requested);
        }
        else if (!scope.ViewsAllWagers)
        {
            if (scope.AgentIds.Count == 0)
                return Fail<WeeklyFiguresResponse>("FORBIDDEN", "Weekly figures are for agents.");
            var agentIds = scope.AgentIds.ToList();
            wagers = wagers.Where(w => agentIds.Contains(w.AgentId));
        }

        var fromUtc = from.UtcDateTime;
        var toUtc = to.UtcDateTime;
        var settled = await wagers
            .Where(w => Settled.Contains(w.Status) && w.GradedAt >= fromUtc && w.GradedAt < toUtc)
            .Select(w => new SettledRow(w.CustomerId, w.CustomerLoginName, w.AgentId, w.Status, w.RiskAmount, w.ActualPayout, w.GradedAt!.Value))
            .ToListAsync(ct);
        var pending = await wagers
            .Where(w => w.Status == WagerStatus.Pending)
            .GroupBy(w => new { w.CustomerId, w.CustomerLoginName, w.AgentId })
            .Select(g => new PendingRow(g.Key.CustomerId, g.Key.CustomerLoginName, g.Key.AgentId, g.Sum(w => w.RiskAmount), g.Count()))
            .ToListAsync(ct);

        var report = Build(from, to, zone, settled, pending);
        logger.LogInformation(
            "Weekly figures for agent {AgentId} ({Scope}): {Players} players, {Settled} graded bets, {From:o} to {To:o} in {TimeZone}",
            agentId, agentId is null ? "caller's agents" : "one agent", report.Players.Count, settled.Count, from, to, timeZone);
        return Result<WeeklyFiguresResponse>.Success(report);
    }

    /// <summary>The local dates from <paramref name="from"/> up to (not including) <paramref name="to"/>.</summary>
    internal static List<DateOnly> LocalDays(DateTimeOffset from, DateTimeOffset to, TimeZoneInfo zone)
    {
        var first = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(from, zone).DateTime);
        var last = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(to.AddTicks(-1), zone).DateTime);
        var days = new List<DateOnly>();
        for (var day = first; day <= last; day = day.AddDays(1)) days.Add(day);
        return days;
    }

    /// <summary>
    /// What a graded bet did to the player: the payout (stake included) less the stake. A loss
    /// with no payout recorded lost its stake; a push or no action with none came to nothing.
    /// </summary>
    internal static decimal Net(WagerStatus status, decimal risk, decimal? payout) =>
        payout is { } paid ? paid - risk : status == WagerStatus.Lost ? -risk : 0m;

    private static WeeklyFiguresResponse Build(
        DateTimeOffset from, DateTimeOffset to, TimeZoneInfo zone, List<SettledRow> settled, List<PendingRow> pending)
    {
        var days = LocalDays(from, to, zone);
        var dayIndex = days.Select((day, index) => (day, index)).ToDictionary(x => x.day, x => x.index);
        var players = new Dictionary<int, PlayerAccumulator>();
        PlayerAccumulator For(int customerId, string login, int agentId) =>
            players.TryGetValue(customerId, out var known)
                ? known
                : players[customerId] = new PlayerAccumulator(customerId, login, agentId, days.Count);

        foreach (var row in settled)
        {
            var gradedUtc = DateTime.SpecifyKind(row.GradedAt, DateTimeKind.Utc);
            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(gradedUtc, zone));
            if (!dayIndex.TryGetValue(day, out var index)) continue; // cannot happen: graded within [from, to)
            var player = For(row.CustomerId, row.LoginName, row.AgentId);
            player.Days[index] += Net(row.Status, row.Risk, row.Payout);
            player.SettledCount++;
        }
        foreach (var row in pending)
        {
            var player = For(row.CustomerId, row.LoginName, row.AgentId);
            player.PendingRisk += row.Risk;
            player.PendingCount += row.Count;
        }

        var rows = players.Values
            .OrderBy(p => p.AgentId).ThenBy(p => p.LoginName, StringComparer.OrdinalIgnoreCase)
            .Select(p => new PlayerFigures(p.CustomerId, p.LoginName, p.AgentId, p.Days, p.Days.Sum(), p.SettledCount, p.PendingRisk, p.PendingCount))
            .ToList();
        var dayTotals = days.Select((_, index) => rows.Sum(p => p.Days[index])).ToList();
        return new WeeklyFiguresResponse(from, to, zone.Id, days, rows, dayTotals, dayTotals.Sum(), rows.Sum(p => p.PendingRisk));
    }

    private static Result<T> Fail<T>(string code, string message) => Result<T>.Failure(message, code);

    private sealed record SettledRow(int CustomerId, string LoginName, int AgentId, WagerStatus Status, decimal Risk, decimal? Payout, DateTime GradedAt);

    private sealed record PendingRow(int CustomerId, string LoginName, int AgentId, decimal Risk, int Count);

    private sealed class PlayerAccumulator(int customerId, string loginName, int agentId, int dayCount)
    {
        public int CustomerId { get; } = customerId;
        public string LoginName { get; } = loginName;
        public int AgentId { get; } = agentId;
        public decimal[] Days { get; } = new decimal[dayCount];
        public int SettledCount { get; set; }
        public decimal PendingRisk { get; set; }
        public int PendingCount { get; set; }
    }
}
