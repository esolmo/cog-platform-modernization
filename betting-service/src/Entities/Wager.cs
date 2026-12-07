namespace BettingService.Entities;

/// <summary>
/// A placed wager. <see cref="CustomerId"/> and <see cref="AgentId"/> are <b>accounts-service</b>
/// ids (the token's <c>domain_id</c>), not keys into betting-service tables: accounts-service owns
/// customers and agents (review finding #20, phase 2). <see cref="AgentId"/> is the customer's
/// agent when the wager was placed; <see cref="CustomerLoginName"/> is a snapshot for display.
/// </summary>
public class Wager
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public int AgentId { get; set; }
    public string CustomerLoginName { get; set; } = string.Empty;
    public WagerType WagerType { get; set; }
    public WagerStatus Status { get; set; } = WagerStatus.Pending;
    public decimal RiskAmount { get; set; }
    public decimal WinAmount { get; set; }
    public decimal? ActualPayout { get; set; }
    public string? TicketNumber { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? GradedAt { get; set; }
    public string? GradedBy { get; set; }

    /// <summary>
    /// The login that placed the wager: the customer itself, its agent, or a ticket writer taking
    /// the customer's call (legacy BetMaker records the ticket writer on the ticket).
    /// </summary>
    public string? PlacedBy { get; set; }
    public string? IdempotencyKey { get; set; }

    /// <summary>
    /// Teasers only: the teaser's tie rule and pay card when the wager was accepted. Grading pays
    /// from these, never from teaser settings that may change later. Null for other types.
    /// </summary>
    public TeaserTerms? Teaser { get; set; }

    /// <summary>
    /// If-bets only: whether a pushed (or no-action) leg still activates the next leg, as legacy
    /// <c>Wager.ContinueOnPushFlag</c>. Otherwise the chain stops at a push.
    /// </summary>
    public bool ContinueOnPush { get; set; }

    public ICollection<WagerItem> Items { get; set; } = new List<WagerItem>();
}

/// <summary>A teaser's terms as accepted (legacy <c>TeaserSpecs.TeaserTies</c> and <c>TeaserPayCard</c>).</summary>
public class TeaserTerms
{
    /// <summary>The teaser placed (<see cref="TeaserSpec"/>); null on terms recorded before it was kept.</summary>
    public int? TeaserSpecId { get; set; }

    /// <summary>The teaser's name when the wager was accepted, for display.</summary>
    public string? Name { get; set; }

    public TeaserTieRule Ties { get; set; }

    /// <summary>The price paid by the number of winning legs, e.g. 2 legs −110, 3 legs +160.</summary>
    public List<TeaserPayout> PayCard { get; set; } = [];
}

public class TeaserPayout
{
    public int Legs { get; set; }

    /// <summary>American odds.</summary>
    public decimal Price { get; set; }
}

/// <summary>How a teaser leg that lands exactly on its teased number is graded (legacy TeaserTies 0/1/2).</summary>
public enum TeaserTieRule
{
    /// <summary>The leg drops out and the teaser is paid for one leg fewer.</summary>
    Push = 0,
    /// <summary>The leg counts as won.</summary>
    Win = 1,
    /// <summary>The teaser loses.</summary>
    Loss = 2
}

public enum WagerType
{
    Straight = 1,
    Parlay = 2,
    Teaser = 3,
    IfBet = 4,
    Reverse = 5,
    ActionReverse = 6
}

public enum WagerStatus
{
    Pending = 1,
    Won = 2,
    Lost = 3,
    Push = 4,
    Cancelled = 5,
    NoAction = 6
}
