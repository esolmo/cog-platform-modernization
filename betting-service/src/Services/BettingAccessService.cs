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
/// <param name="ActsForAnyCustomer">
/// Staff with Wagers.Create, e.g. a ticket writer (legacy BetMaker): opens any customer and posts
/// wagers for it. It is no agent: it does not change a customer's teasers.
/// </param>
/// <param name="ViewsAnyCustomer">
/// Staff with Wagers.Read (Supervisor, ReadOnly, AgentManager, LinesMaker, TicketWriter, ...):
/// sees any customer's wagers and every agent's wager lists, and changes none.
/// </param>
/// <param name="CancelsAnyWager">Staff with Wagers.Cancel (legacy "Delete Wagers"): cancels any pending wager.</param>
public sealed record BettingScope(
    bool IsUnrestricted, int? OwnCustomerId, IReadOnlySet<int> AgentIds,
    bool IsUnavailable = false, bool ActsForAnyCustomer = false,
    bool ViewsAnyCustomer = false, bool CancelsAnyWager = false)
{
    public static readonly BettingScope Nothing = new(false, null, new HashSet<int>());
    public static readonly BettingScope Everything = new(true, null, new HashSet<int>());
    public static readonly BettingScope Unavailable = new(false, null, new HashSet<int>(), IsUnavailable: true);

    /// <summary>Staff scope from the caller's wager permissions.</summary>
    public static BettingScope Staff(bool places, bool views, bool cancels) =>
        new(false, null, new HashSet<int>(), ActsForAnyCustomer: places, ViewsAnyCustomer: views, CancelsAnyWager: cancels);

    /// <summary>The agent's own records: its subtree (teasers, shades). Staff viewers are not agents.</summary>
    public bool CanSeeAgent(int agentId) => IsUnrestricted || AgentIds.Contains(agentId);

    /// <summary>An agent's wager lists (pending, graded): its subtree, or any agent for staff viewers.</summary>
    public bool CanViewAgentWagers(int agentId) => ViewsAllWagers || AgentIds.Contains(agentId);

    /// <summary>Every wager, unfiltered: Admin, services and staff viewers.</summary>
    public bool ViewsAllWagers => IsUnrestricted || ViewsAnyCustomer;

    public bool CanSeeCustomer(int customerId, int customerAgentId) =>
        CanWagerFor(customerId, customerAgentId) || ViewsAnyCustomer;

    /// <summary>Post a wager for the customer: itself, its agents, Admin, or staff with Wagers.Create.</summary>
    public bool CanWagerFor(int customerId, int customerAgentId) =>
        IsUnrestricted || ActsForAnyCustomer || OwnCustomerId == customerId || AgentIds.Contains(customerAgentId);

    /// <summary>Not tied to an agent hierarchy, nor to one customer: sees no customer at all.</summary>
    public bool SeesNoCustomer =>
        !IsUnrestricted && !ActsForAnyCustomer && !ViewsAnyCustomer && OwnCustomerId is null && AgentIds.Count == 0;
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
        var key = $"{caller.UserType}|{caller.DomainId}|{string.Join(',', caller.Roles)}|{string.Join(',', caller.Permissions)}";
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

        // Staff: rights from the permissions auth-service gives their role, on any customer.
        if (caller.IsEmployee)
        {
            var places  = caller.HasStaffPermission(CogPermissions.WagersCreate);
            var views   = caller.HasStaffPermission(CogPermissions.WagersRead);
            var cancels = caller.HasStaffPermission(CogPermissions.WagersCancel);
            if (places || views || cancels)
                return BettingScope.Staff(places, views, cancels);
        }

        // Staff without wager permissions, and agent/customer logins not linked to an accounts record.
        return BettingScope.Nothing;
    }
}
