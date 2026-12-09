using AccountsService.Common;
using AccountsService.Data;
using AccountsService.Models.Responses;
using Microsoft.EntityFrameworkCore;

namespace AccountsService.Services;

/// <summary>
/// What the IP Checker looks for: without <see cref="CustomerId"/> or <see cref="IpAddress"/>,
/// the addresses two or more players shared (legacy "Possible Match Report"); with
/// <see cref="CustomerId"/>, every address that player used; with <see cref="IpAddress"/>, the
/// players on that address.
/// </summary>
public sealed record IpReportQuery(int Days, int? CustomerId = null, string? IpAddress = null)
{
    public const int MaxDays = 28;

    public string? Problem =>
        Days is < 1 or > MaxDays ? $"Days must be between 1 and {MaxDays}."
        : CustomerId is not null && !string.IsNullOrWhiteSpace(IpAddress) ? "Search for a player or an address, not both."
        : null;
}

public interface IIpReportService
{
    /// <summary>
    /// The IP Checker over the players under <paramref name="agentId"/> and its sub-agents.
    /// NOT_FOUND for an unknown agent or a player outside it, INVALID_REQUEST for a bad query,
    /// AUTH_UNAVAILABLE when the sign-in history cannot be read.
    /// </summary>
    Task<Result<IpReportResponse>> GetIpReportAsync(int agentId, IpReportQuery query, CancellationToken ct);
}

public sealed class IpReportService(
    AccountsDbContext db, ILoginHistoryClient loginHistory, TimeProvider clock, ILogger<IpReportService> logger) : IIpReportService
{
    public async Task<Result<IpReportResponse>> GetIpReportAsync(int agentId, IpReportQuery query, CancellationToken ct)
    {
        if (query.Problem is { } problem)
            return Result<IpReportResponse>.Failure(problem, "INVALID_REQUEST");

        var edges = await db.Agents.AsNoTracking().Select(a => new AgentEdge(a.Id, a.ParentAgentId)).ToListAsync(ct);
        if (!edges.Any(e => e.Id == agentId))
            return Result<IpReportResponse>.Failure($"Agent {agentId} not found.", "NOT_FOUND");
        var agentIds = AgentTree.Subtree(edges, agentId).ToList();
        var players = await db.Customers.AsNoTracking()
            .Where(c => agentIds.Contains(c.AgentId))
            .Select(c => new { c.Id, c.LoginName, c.AgentId, AgentLoginName = c.Agent.LoginName })
            .ToDictionaryAsync(c => c.Id, ct);
        if (query.CustomerId is { } wanted && !players.ContainsKey(wanted))
            return Result<IpReportResponse>.Failure($"Player {wanted} is not under agent {agentId}.", "NOT_FOUND");

        var since = clock.GetUtcNow().AddDays(-query.Days);
        var history = await loginHistory.GetCustomerLoginIpsAsync(players.Keys.ToList(), since, ct);
        if (!history.IsSuccess)
            return Result<IpReportResponse>.Failure(history.Error!, history.ErrorCode!);

        var ip = query.IpAddress?.Trim();
        var byAddress = history.Value!
            .Where(r => players.ContainsKey(r.CustomerId))
            .GroupBy(r => r.IpAddress)
            .Where(g => query.CustomerId is { } customerId ? g.Any(r => r.CustomerId == customerId)
                        : !string.IsNullOrEmpty(ip) ? string.Equals(g.Key, ip, StringComparison.OrdinalIgnoreCase)
                        : g.Select(r => r.CustomerId).Distinct().Count() > 1)
            .Select(g => new IpAddressGroup(g.Key, g.Min(r => r.FirstAt), g.Max(r => r.LastAt),
                g.GroupBy(r => r.CustomerId)
                    .Select(p =>
                    {
                        var player = players[p.Key];
                        return new IpPlayer(p.Key, player.LoginName, player.AgentId, player.AgentLoginName,
                            p.Sum(r => r.Logins), p.Min(r => r.FirstAt), p.Max(r => r.LastAt));
                    })
                    .OrderBy(p => p.LoginName, StringComparer.OrdinalIgnoreCase)
                    .ToList()))
            .OrderByDescending(g => g.Players.Count).ThenByDescending(g => g.LastAt).ThenBy(g => g.IpAddress, StringComparer.Ordinal)
            .ToList();

        logger.LogInformation("IP report for agent {AgentId} ({Players} players, {Days} days, {Mode}): {Addresses} addresses",
            agentId, players.Count, query.Days,
            query.CustomerId is not null ? "player" : !string.IsNullOrEmpty(ip) ? "address" : "matches", byAddress.Count);
        return Result<IpReportResponse>.Success(new IpReportResponse(query.Days, since, byAddress));
    }
}
