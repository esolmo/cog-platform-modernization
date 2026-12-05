using Cog.ServiceDefaults.Directory;
using Cog.ServiceDefaults.Security;

namespace BettingService.Services;

/// <summary>
/// What a caller may see or do in betting-service (review findings #3, #10 and #20).
/// All ids are accounts-service ids: a customer is the token's <c>domain_id</c>, and an agent
/// reaches every agent in its accounts-service subtree (read from the directory).
/// </summary>
/// <param name="IsUnavailable">
/// accounts-service could not say what the caller may see. Callers answer 503; this is never
/// treated as "nothing visible", which would look like a missing wager.
/// </param>
public sealed record BettingScope(bool IsUnrestricted, int? OwnCustomerId, IReadOnlySet<int> AgentIds, bool IsUnavailable = false)
{
    public static readonly BettingScope Nothing = new(false, null, new HashSet<int>());
    public static readonly BettingScope Everything = new(true, null, new HashSet<int>());
    public static readonly BettingScope Unavailable = new(false, null, new HashSet<int>(), IsUnavailable: true);

    public bool CanSeeAgent(int agentId) => IsUnrestricted || AgentIds.Contains(agentId);

    public bool CanSeeCustomer(int customerId, int customerAgentId) =>
        IsUnrestricted || OwnCustomerId == customerId || AgentIds.Contains(customerAgentId);
}

public interface IBettingAccessService
{
    Task<BettingScope> GetScopeAsync(CogPrincipal caller, CancellationToken ct);
}

public sealed class BettingAccessService(IAccountsDirectoryClient directory, ILogger<BettingAccessService> logger)
    : IBettingAccessService
{
    private (string Key, BettingScope Scope)? _cached;

    public async Task<BettingScope> GetScopeAsync(CogPrincipal caller, CancellationToken ct)
    {
        var key = $"{caller.UserType}|{caller.DomainId}|{string.Join(',', caller.Roles)}";
        if (_cached is { } cached && cached.Key == key) return cached.Scope;
        var scope = await ResolveAsync(caller, ct);
        if (!scope.IsUnavailable)
            _cached = (key, scope);
        return scope;
    }

    private async Task<BettingScope> ResolveAsync(CogPrincipal caller, CancellationToken ct)
    {
        if (caller.HasUnrestrictedAccess)
            return BettingScope.Everything;

        if (caller.CustomerId is { } customerId)
            return new BettingScope(false, customerId, new HashSet<int>());

        if (caller.AgentId is { } agentId)
        {
            var subtree = await directory.GetAgentSubtreeAsync(agentId, ct);
            switch (subtree.Outcome)
            {
                case DirectoryOutcome.Found:
                    return new BettingScope(false, null, subtree.Value!.AgentIds.ToHashSet());
                case DirectoryOutcome.NotFound:
                    logger.LogWarning("Agent token for {Login} names agent {AgentId}, which accounts-service does not know",
                        caller.AuditName, agentId);
                    return BettingScope.Nothing;
                default:
                    return BettingScope.Unavailable;
            }
        }

        // Employees without Admin, and agent/customer logins not linked to an accounts record.
        return BettingScope.Nothing;
    }
}
