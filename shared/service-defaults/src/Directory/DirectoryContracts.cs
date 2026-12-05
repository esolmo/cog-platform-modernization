namespace Cog.ServiceDefaults.Directory;

/// <summary>
/// What other services may know about a customer, as owned by accounts-service
/// (<c>GET /api/directory/customers/...</c>). Ids are accounts-service ids, the same as the
/// <c>domain_id</c> claim of customer tokens.
/// </summary>
/// <param name="Status">accounts-service status name: Active, Inactive or Suspended.</param>
/// <param name="CanWager">True only when the customer is active and its status is Active.</param>
public sealed record DirectoryCustomer(
    int Id,
    string LoginName,
    int AgentId,
    string Status,
    bool CanWager,
    DirectoryWagerLimits WagerLimits);

/// <summary>A customer's wager limits. A limit of 0 means "not set" (no wagers of that type).</summary>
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
