using AccountsService.Authorization;
using AccountsService.Data;
using AccountsService.Entities;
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
///   <item>Staff (Employee logins): the whole book, for the records their permissions open:
///         any Accounts.* permission opens every customer, Agents.* or Accounts.* every agent.
///         What they may do there is set by the endpoint's policy (AccountsPolicies).</item>
///   <item>Anyone else (e.g. a lines manager): nothing.</item>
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

    /// <summary>
    /// Whether the caller may post this kind of transaction. Admins and agents may post any kind
    /// (the endpoint's policy and the customer's hierarchy are checked separately); staff need
    /// the permission <see cref="StaffTransactionRules"/> names.
    /// </summary>
    bool CanPostTransaction(CogPrincipal caller, TransactionCode code, TransactionType type);

    /// <summary>Whether the caller may create an agent with no parent (a top-level office).</summary>
    bool CanCreateTopLevelAgent(CogPrincipal caller);
}

public sealed class AccountAccessService(AccountsDbContext db, ILogger<AccountAccessService> logger) : IAccountAccessService
{
    private static readonly IReadOnlySet<int> NoAgents = new HashSet<int>();
    private IReadOnlySet<int>? _cachedSubtree;
    private int? _cachedSubtreeRoot;

    public async Task<IReadOnlySet<int>?> GetAccessibleAgentIdsAsync(CogPrincipal caller, CancellationToken ct)
    {
        if (caller.HasUnrestrictedAccess || IsAccountsStaff(caller))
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
        if (caller.HasUnrestrictedAccess || caller.HasStaffPermission(AccountsPolicies.CustomerStaffPermissions))
            return true;

        bool allowed;
        if (caller.CustomerId is { } ownCustomerId)
        {
            allowed = ids.All(id => id == ownCustomerId);
        }
        else if (caller.IsEmployee)
        {
            // Staff without a customer permission (e.g. Agents.Read only) see agents, not customers.
            allowed = false;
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

    public bool CanPostTransaction(CogPrincipal caller, TransactionCode code, TransactionType type)
    {
        if (caller.HasUnrestrictedAccess || caller.IsInAnyRole(CogRoles.MasterAgent, CogRoles.Agent, CogRoles.SubAgent))
            return true;

        var required = StaffTransactionRules.RequiredPermission(code, type);
        var allowed  = caller.HasStaffPermission(required);
        if (!allowed)
            logger.LogWarning("Access denied: {Caller} ({UserType}) lacks {Permission} to post a {Code} {Type} transaction",
                caller.AuditName, caller.UserType, required, code, type);
        return allowed;
    }

    public bool CanCreateTopLevelAgent(CogPrincipal caller) =>
        caller.HasUnrestrictedAccess || caller.HasStaffPermission(CogPermissions.AgentsManage);

    /// <summary>Staff whose permissions open accounts-service records: they see the whole book.</summary>
    private static bool IsAccountsStaff(CogPrincipal caller) =>
        caller.HasStaffPermission([.. AccountsPolicies.CustomerStaffPermissions, .. AccountsPolicies.AgentStaffPermissions]);
}
