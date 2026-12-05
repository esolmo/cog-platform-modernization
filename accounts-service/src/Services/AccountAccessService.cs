using AccountsService.Data;
using Cog.ServiceDefaults.Security;
using Microsoft.EntityFrameworkCore;

namespace AccountsService.Services;

/// <summary>
/// Ownership / tenancy rules for accounts-service (code review finding #2).
/// <list type="bullet">
///   <item>Admins and internal services: everything.</item>
///   <item>Agents (MasterAgent/Agent/SubAgent logins): their own agent and every agent below it,
///         and the customers of those agents.</item>
///   <item>Customers: only their own customer record.</item>
///   <item>Anyone else (e.g. employees without Admin): nothing.</item>
/// </list>
/// Scoped per request; the caller's agent subtree is computed once and cached.
/// </summary>
public interface IAccountAccessService
{
    Task<bool> CanAccessCustomerAsync(CogPrincipal caller, int customerId, CancellationToken ct);
    Task<bool> CanAccessCustomersAsync(CogPrincipal caller, IEnumerable<int> customerIds, CancellationToken ct);
    Task<bool> CanAccessAgentAsync(CogPrincipal caller, int agentId, CancellationToken ct);

    /// <summary>Agent ids the caller may see, or <c>null</c> for unrestricted callers.</summary>
    Task<IReadOnlySet<int>?> GetAccessibleAgentIdsAsync(CogPrincipal caller, CancellationToken ct);
}

public sealed class AccountAccessService(AccountsDbContext db, ILogger<AccountAccessService> logger) : IAccountAccessService
{
    private static readonly IReadOnlySet<int> NoAgents = new HashSet<int>();
    private IReadOnlySet<int>? _cachedSubtree;
    private int? _cachedSubtreeRoot;

    public async Task<IReadOnlySet<int>?> GetAccessibleAgentIdsAsync(CogPrincipal caller, CancellationToken ct)
    {
        if (caller.HasUnrestrictedAccess)
            return null;

        if (caller.AgentId is not { } rootAgentId)
            return NoAgents;

        if (_cachedSubtree is not null && _cachedSubtreeRoot == rootAgentId)
            return _cachedSubtree;

        // Same breadth-first walk as AgentService.GetAllSubAgentIdsAsync (replaces the legacy
        // fn_GetSubAgentHierarchyByID). Only (Id, ParentId) pairs are loaded.
        var edges = await db.Agents.AsNoTracking()
            .Select(a => new { a.Id, a.ParentAgentId })
            .ToListAsync(ct);
        var childrenByParent = edges
            .Where(e => e.ParentAgentId.HasValue)
            .ToLookup(e => e.ParentAgentId!.Value, e => e.Id);

        var subtree = new HashSet<int>();
        if (edges.Any(e => e.Id == rootAgentId))
        {
            var queue = new Queue<int>([rootAgentId]);
            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                if (!subtree.Add(current)) continue; // guards against a corrupt cyclic hierarchy
                foreach (var child in childrenByParent[current])
                    queue.Enqueue(child);
            }
        }

        _cachedSubtree     = subtree;
        _cachedSubtreeRoot = rootAgentId;
        return subtree;
    }

    public async Task<bool> CanAccessAgentAsync(CogPrincipal caller, int agentId, CancellationToken ct)
    {
        var accessible = await GetAccessibleAgentIdsAsync(caller, ct);
        var allowed = accessible is null || accessible.Contains(agentId);
        if (!allowed)
            logger.LogWarning("Access denied: {Caller} ({UserType}) requested agent {AgentId}",
                caller.AuditName, caller.UserType, agentId);
        return allowed;
    }

    public Task<bool> CanAccessCustomerAsync(CogPrincipal caller, int customerId, CancellationToken ct) =>
        CanAccessCustomersAsync(caller, [customerId], ct);

    public async Task<bool> CanAccessCustomersAsync(CogPrincipal caller, IEnumerable<int> customerIds, CancellationToken ct)
    {
        var ids = customerIds.Distinct().ToList();
        if (caller.HasUnrestrictedAccess)
            return true;

        bool allowed;
        if (caller.CustomerId is { } ownCustomerId)
        {
            allowed = ids.All(id => id == ownCustomerId);
        }
        else
        {
            var accessibleAgents = await GetAccessibleAgentIdsAsync(caller, ct);
            if (accessibleAgents is null || accessibleAgents.Count == 0)
            {
                allowed = accessibleAgents is null;
            }
            else
            {
                // Unknown customer ids are treated as accessible here so the endpoint can answer
                // 404 as before; existing customers must belong to the caller's hierarchy.
                var owners = await db.Customers.AsNoTracking()
                    .Where(c => ids.Contains(c.Id))
                    .Select(c => c.AgentId)
                    .ToListAsync(ct);
                allowed = owners.All(accessibleAgents.Contains);
            }
        }

        if (!allowed)
            logger.LogWarning("Access denied: {Caller} ({UserType}) requested customer(s) {CustomerIds}",
                caller.AuditName, caller.UserType, string.Join(",", ids));
        return allowed;
    }
}
