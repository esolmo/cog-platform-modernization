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

    public async Task<DirectoryAgentSubtree?> GetAgentSubtreeAsync(int agentId, CancellationToken ct)
    {
        var edges = await db.Agents.AsNoTracking()
            .Select(a => new { a.Id, a.ParentAgentId })
            .ToListAsync(ct);
        if (!edges.Any(e => e.Id == agentId))
            return null;

        var children = edges.Where(e => e.ParentAgentId.HasValue).ToLookup(e => e.ParentAgentId!.Value, e => e.Id);
        var subtree = new List<int>();
        var seen = new HashSet<int>();
        var queue = new Queue<int>([agentId]);
        while (queue.Count > 0)
        {
            var id = queue.Dequeue();
            if (!seen.Add(id)) continue;   // guards against a cycle in bad data
            subtree.Add(id);
            foreach (var child in children[id]) queue.Enqueue(child);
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
                ? new DirectoryWagerLimits(0, 0, 0, 0, 0, 0, 0)
                : new DirectoryWagerLimits(
                    c.Limits.MaxStraightWager,
                    c.Limits.MaxParlayWager,
                    c.Limits.MaxParlayPayout,
                    c.Limits.MaxParlayLegs,
                    c.Limits.MaxTeaserWager,
                    c.Limits.MaxIfBetWager,
                    c.Limits.MinimumWager)));
}
