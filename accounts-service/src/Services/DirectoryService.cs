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
