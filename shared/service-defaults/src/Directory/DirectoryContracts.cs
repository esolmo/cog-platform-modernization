namespace Cog.ServiceDefaults.Directory;

/// <summary>
/// What other services may know about a customer, as owned by accounts-service
/// (<c>GET /api/directory/customers/...</c>). Ids are accounts-service ids, the same as the
/// <c>domain_id</c> claim of customer tokens.
/// </summary>
/// <param name="Status">accounts-service status name: Active, Inactive or Suspended.</param>
/// <param name="CanWager">True only when the customer is active and its status is Active.</param>
/// <param name="WagerLimits">Null when the customer has no limits configured: no restriction,
/// as betting-service has always treated a customer without limits.</param>
public sealed record DirectoryCustomer(
    int Id,
    string LoginName,
    int AgentId,
    string Status,
    bool CanWager,
    DirectoryWagerLimits? WagerLimits);

/// <summary>
/// A customer's wager limits, with betting-service's meaning: a maximum of <b>0 means no limit</b>
/// for that wager type (not "no wagers allowed"). <see cref="MinWager"/> applies as given.
/// </summary>
public sealed record DirectoryWagerLimits(
    decimal MaxStraight,
    decimal MaxParlay,
    decimal MaxParlayPayout,
    int MaxParlayLegs,
    decimal MaxTeaser,
    decimal MaxIfBet,
    decimal MinWager);

/// <summary>An agent and every agent below it (the agent itself is always included).</summary>
public sealed record DirectoryAgentSubtree(int AgentId, IReadOnlyList<int> AgentIds);

/// <summary>
/// An agent and every agent above it, nearest first: the agent itself, its parent, and so on up
/// to the top (master) agent.
/// </summary>
public sealed record DirectoryAgentAncestry(int AgentId, IReadOnlyList<int> AgentIds);

/// <summary>
/// The ProblemDetails <c>type</c> of the directory's own 404. Any other 404 (a wrong base URL,
/// an ingress or proxy) means the directory was not reached, so the client reports it as
/// <see cref="DirectoryOutcome.Unavailable"/> rather than "not found".
/// </summary>
public static class DirectoryProblemTypes
{
    public const string NotFound = "urn:cog:directory:not-found";
}
