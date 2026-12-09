using BettingService.Data;
using BettingService.Entities;
using BettingService.Models.Responses;
using Cog.Domain.Common;
using Cog.ServiceDefaults.Directory;
using Cog.ServiceDefaults.Security;
using Microsoft.EntityFrameworkCore;

namespace BettingService.Services;

public interface IAgentReportService
{
    /// <summary>
    /// What each player won or lost per day, from <paramref name="from"/> (inclusive) to
    /// <paramref name="to"/> (exclusive), days counted in <paramref name="timeZone"/> (IANA).
    /// <paramref name="agentId"/> narrows it to that agent and the agents under it; without it an
    /// agent sees its whole subtree.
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
    IAccountsDirectoryClient directory,
    ILogger<AgentReportService> logger) : IAgentReportService
{
    /// <summary>The longest period one report covers: a month, as the legacy reports allow.</summary>
    public const int MaxDays = 31;

    /// <summary>
    /// Graded bets are added up in SQL per quarter hour, then put into local days here: every
    /// time zone's offset is a whole number of quarter hours (+5:30, +5:45), so no bet lands in
    /// the wrong day, and a month of a whole book is at most players × 2,976 rows.
    /// </summary>
    private const int BucketMinutes = 15;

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
            return Unavailable<WeeklyFiguresResponse>();

        var wagers = db.Wagers.AsNoTracking();
        if (agentId is { } requested)
        {
            if (!scope.CanViewAgentWagers(requested))
                return Fail<WeeklyFiguresResponse>("FORBIDDEN", "You may not view this agent's figures.");
            // The agent and every agent under it, as the legacy agent picker shows them.
            var subtree = await directory.GetAgentSubtreeAsync(requested, ct);
            if (subtree.Outcome == DirectoryOutcome.NotFound)
                return Fail<WeeklyFiguresResponse>("NOT_FOUND", $"Agent {requested} not found.");
            if (subtree.Outcome != DirectoryOutcome.Found)
                return Unavailable<WeeklyFiguresResponse>();
            var agentIds = subtree.Value!.AgentIds.ToList();
            wagers = wagers.Where(w => agentIds.Contains(w.AgentId));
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
        // What each bet did to the player: the payout (stake included) less the stake; a loss
        // with no payout recorded lost its stake, a push or no action with none came to nothing.
        var settled = await wagers
            .Where(w => (w.Status == WagerStatus.Won || w.Status == WagerStatus.Lost
                         || w.Status == WagerStatus.Push || w.Status == WagerStatus.NoAction)
                        && w.GradedAt >= fromUtc && w.GradedAt < toUtc)
            .GroupBy(w => new
            {
                w.CustomerId,
                w.AgentId,
                w.GradedAt!.Value.Year,
                w.GradedAt.Value.Month,
                w.GradedAt.Value.Day,
                w.GradedAt.Value.Hour,
                Quarter = w.GradedAt.Value.Minute / BucketMinutes,
            })
            .Select(g => new SettledBucket(
                g.Key.CustomerId,
                g.Max(w => w.CustomerLoginName),
                g.Key.AgentId,
                new DateTime(g.Key.Year, g.Key.Month, g.Key.Day, g.Key.Hour, g.Key.Quarter * BucketMinutes, 0, DateTimeKind.Utc),
                g.Sum(w => w.ActualPayout != null
                    ? w.ActualPayout.Value - w.RiskAmount
                    : w.Status == WagerStatus.Lost ? -w.RiskAmount : 0m),
                g.Count()))
            .ToListAsync(ct);
        var pending = await wagers
            .Where(w => w.Status == WagerStatus.Pending)
            .GroupBy(w => new { w.CustomerId, w.AgentId })
            .Select(g => new PendingRow(g.Key.CustomerId, g.Max(w => w.CustomerLoginName), g.Key.AgentId, g.Sum(w => w.RiskAmount), g.Count()))
            .ToListAsync(ct);

        var report = Build(from, to, zone, settled, pending);
        logger.LogInformation(
            "Weekly figures for {Scope}: {Players} players, {Graded} graded bets, {From:o} to {To:o} in {TimeZone}",
            agentId is null ? "the caller's agents" : $"agent {agentId} and its sub-agents",
            report.Players.Count, settled.Sum(b => b.Count), from, to, timeZone);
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

    private static WeeklyFiguresResponse Build(
        DateTimeOffset from, DateTimeOffset to, TimeZoneInfo zone, List<SettledBucket> settled, List<PendingRow> pending)
    {
        var days = LocalDays(from, to, zone);
        var dayIndex = days.Select((day, index) => (day, index)).ToDictionary(x => x.day, x => x.index);
        var players = new Dictionary<int, PlayerAccumulator>();
        PlayerAccumulator For(int customerId, string login, int agentId) =>
            players.TryGetValue(customerId, out var known)
                ? known
                : players[customerId] = new PlayerAccumulator(customerId, login, agentId, days.Count);

        foreach (var bucket in settled)
        {
            var bucketUtc = DateTime.SpecifyKind(bucket.StartUtc, DateTimeKind.Utc);
            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(bucketUtc, zone));
            if (!dayIndex.TryGetValue(day, out var index)) continue; // cannot happen: graded within [from, to)
            var player = For(bucket.CustomerId, bucket.LoginName, bucket.AgentId);
            player.Days[index] += bucket.Net;
            player.SettledCount += bucket.Count;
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

    private static Result<T> Unavailable<T>() => Fail<T>("ACCOUNTS_UNAVAILABLE", "Accounts are unavailable; try again shortly.");

    /// <summary>A player's graded bets in one quarter hour (UTC): their total result and count.</summary>
    private sealed record SettledBucket(int CustomerId, string LoginName, int AgentId, DateTime StartUtc, decimal Net, int Count);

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
