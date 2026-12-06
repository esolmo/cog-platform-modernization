using AccountsService.Data;
using AccountsService.Entities;
using Cog.ServiceDefaults.Directory;
using Microsoft.EntityFrameworkCore;

namespace AccountsService.Services;

/// <summary>
/// Read-only view of customers and the agent tree for other services (review finding #20,
/// phase 1). accounts-service owns this data; callers read it instead of keeping copies.
/// </summary>
public interface IDirectoryService
{
    Task<DirectoryCustomer?> GetCustomerAsync(int customerId, CancellationToken ct);
    Task<DirectoryCustomer?> GetCustomerByLoginAsync(string loginName, CancellationToken ct);

    /// <summary>The agent and all agents below it, or null when the agent does not exist.</summary>
    Task<DirectoryAgentSubtree?> GetAgentSubtreeAsync(int agentId, CancellationToken ct);

    /// <summary>The agent and the agents above it, nearest first, or null when the agent does not exist.</summary>
    Task<DirectoryAgentAncestry?> GetAgentAncestryAsync(int agentId, CancellationToken ct);
}

public sealed class DirectoryService(AccountsDbContext db) : IDirectoryService
{
    public Task<DirectoryCustomer?> GetCustomerAsync(int customerId, CancellationToken ct) =>
        Project(db.Customers.Where(c => c.Id == customerId)).FirstOrDefaultAsync(ct);

    public Task<DirectoryCustomer?> GetCustomerByLoginAsync(string loginName, CancellationToken ct) =>
        Project(db.Customers.Where(c => c.LoginName == loginName)).FirstOrDefaultAsync(ct);

    /// <summary>
    /// Deepest hierarchy walked. Real trees are a handful of levels (master, agent, sub-agents);
    /// the cap only bounds the work if bad data ever forms a very long chain.
    /// </summary>
    internal const int MaxDepth = 64;

    /// <summary>
    /// Walks the tree one level per query, so it reads only the subtree's rows (not the whole
    /// Agents table) and runs at most <see cref="MaxDepth"/> queries.
    /// </summary>
    public async Task<DirectoryAgentSubtree?> GetAgentSubtreeAsync(int agentId, CancellationToken ct)
    {
        if (!await db.Agents.AsNoTracking().AnyAsync(a => a.Id == agentId, ct))
            return null;

        var subtree = new List<int> { agentId };
        var seen = new HashSet<int> { agentId };
        var frontier = new List<int> { agentId };

        for (var depth = 0; frontier.Count > 0 && depth < MaxDepth; depth++)
        {
            var parents = frontier;
            var children = await db.Agents.AsNoTracking()
                .Where(a => a.ParentAgentId.HasValue && parents.Contains(a.ParentAgentId.Value))
                .Select(a => a.Id)
                .ToListAsync(ct);

            frontier = children.Where(seen.Add).ToList();   // seen guards against a cycle in bad data
            subtree.AddRange(frontier);
        }
        return new DirectoryAgentSubtree(agentId, subtree);
    }

    /// <summary>
    /// Walks up one parent per query, at most <see cref="MaxDepth"/> levels. A cycle in bad data
    /// stops at the first agent seen twice; a parent id with no agent row ends the chain.
    /// </summary>
    public async Task<DirectoryAgentAncestry?> GetAgentAncestryAsync(int agentId, CancellationToken ct)
    {
        var start = await db.Agents.AsNoTracking()
            .Where(a => a.Id == agentId)
            .Select(a => new { a.ParentAgentId })
            .FirstOrDefaultAsync(ct);
        if (start is null)
            return null;

        var chain = new List<int> { agentId };
        var seen = new HashSet<int> { agentId };
        var parent = start.ParentAgentId;
        for (var depth = 0; parent is { } parentId && depth < MaxDepth && seen.Add(parentId); depth++)
        {
            var row = await db.Agents.AsNoTracking()
                .Where(a => a.Id == parentId)
                .Select(a => new { a.ParentAgentId })
                .FirstOrDefaultAsync(ct);
            if (row is null) break;
            chain.Add(parentId);
            parent = row.ParentAgentId;
        }
        return new DirectoryAgentAncestry(agentId, chain);
    }

    private static IQueryable<DirectoryCustomer> Project(IQueryable<Customer> customers) =>
        customers.AsNoTracking().Select(c => new DirectoryCustomer(
            c.Id,
            c.LoginName,
            c.AgentId,
            c.Status.ToString(),
            c.IsActive && c.Status == CustomerStatus.Active,
            c.Limits == null
                ? null   // no limits configured: no restriction
                : new DirectoryWagerLimits(
                    c.Limits.MaxStraightWager,
                    c.Limits.MaxParlayWager,
                    c.Limits.MaxParlayPayout,
                    c.Limits.MaxParlayLegs,
                    c.Limits.MaxTeaserWager,
                    c.Limits.MaxIfBetWager,
                    c.Limits.MinimumWager)));
}
