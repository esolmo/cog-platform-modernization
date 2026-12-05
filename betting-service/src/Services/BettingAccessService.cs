using BettingService.Data;
using Cog.ServiceDefaults.Security;
using Microsoft.EntityFrameworkCore;

namespace BettingService.Services;

/// <summary>
/// What a caller may see or do in betting-service (review findings #3 and #10).
/// betting-service has its own Customer/Agent ids, provisioned by login name, so callers are
/// matched by the token's <c>login_name</c> rather than <c>domain_id</c> (which holds
/// accounts-service ids).
/// </summary>
public sealed record BettingScope(bool IsUnrestricted, int? OwnCustomerId, IReadOnlySet<int> AgentIds)
{
    public static readonly BettingScope Nothing = new(false, null, new HashSet<int>());
    public static readonly BettingScope Everything = new(true, null, new HashSet<int>());

    public bool CanSeeAgent(int agentId) => IsUnrestricted || AgentIds.Contains(agentId);

    public bool CanSeeCustomer(int customerId, int customerAgentId) =>
        IsUnrestricted || OwnCustomerId == customerId || AgentIds.Contains(customerAgentId);
}

public interface IBettingAccessService
{
    Task<BettingScope> GetScopeAsync(CogPrincipal caller, CancellationToken ct);
}

public sealed class BettingAccessService(BettingDbContext db) : IBettingAccessService
{
    private (string Key, BettingScope Scope)? _cached;

    public async Task<BettingScope> GetScopeAsync(CogPrincipal caller, CancellationToken ct)
    {
        var key = $"{caller.UserType}|{caller.LoginName}|{string.Join(',', caller.Roles)}";
        if (_cached is { } cached && cached.Key == key) return cached.Scope;
        var scope = await ResolveAsync(caller, ct);
        _cached = (key, scope);
        return scope;
    }

    private async Task<BettingScope> ResolveAsync(CogPrincipal caller, CancellationToken ct)
    {
        if (caller.HasUnrestrictedAccess)
            return BettingScope.Everything;

        if (caller.IsCustomer)
        {
            var customerId = await db.Customers.AsNoTracking()
                .Where(c => c.LoginName == caller.LoginName)
                .Select(c => (int?)c.Id)
                .FirstOrDefaultAsync(ct);
            return customerId is null ? BettingScope.Nothing : new BettingScope(false, customerId, new HashSet<int>());
        }

        if (caller.IsAgent)
        {
            var edges = await db.Agents.AsNoTracking()
                .Select(a => new { a.Id, a.ParentAgentId, a.LoginName })
                .ToListAsync(ct);
            var root = edges.FirstOrDefault(e => string.Equals(e.LoginName, caller.LoginName, StringComparison.OrdinalIgnoreCase));
            if (root is null)
                return BettingScope.Nothing;

            var children = edges.Where(e => e.ParentAgentId.HasValue).ToLookup(e => e.ParentAgentId!.Value, e => e.Id);
            var subtree = new HashSet<int>();
            var queue = new Queue<int>([root.Id]);
            while (queue.Count > 0)
            {
                var id = queue.Dequeue();
                if (!subtree.Add(id)) continue;
                foreach (var child in children[id]) queue.Enqueue(child);
            }
            return new BettingScope(false, null, subtree);
        }

        return BettingScope.Nothing;
    }
}
