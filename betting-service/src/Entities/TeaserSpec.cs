namespace BettingService.Entities;

/// <summary>
/// A teaser customers can be offered (legacy <c>TeaserSpecs</c>, <c>TeaserSportSpecs</c> and
/// <c>TeaserPayCard</c>). Placing a teaser copies its tie rule and the pay card for the number of
/// legs picked into the wager (<see cref="TeaserTerms"/>), so later changes here never change the
/// price of a wager already accepted.
/// </summary>
public class TeaserSpec
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public TeaserTieRule Ties { get; set; }
    public int MinPicks { get; set; }
    public int MaxPicks { get; set; }

    /// <summary>A suspended teaser cannot be placed; wagers already accepted are not affected.</summary>
    public bool IsSuspended { get; set; }

    /// <summary>
    /// Offered to every customer without a teaser list of its own (legacy
    /// <c>TeaserSpecs.BaseOfferingFlag</c>, which seeded each new customer's <c>CustTeaser</c> rows).
    /// </summary>
    public bool IsBaseOffering { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<TeaserSportRule> SportRules { get; set; } = new List<TeaserSportRule>();
    public ICollection<TeaserPayCardEntry> PayCard { get; set; } = new List<TeaserPayCardEntry>();
}

/// <summary>
/// How many points a sport's spread or total legs are teased by. A sport and market without a
/// rule cannot be teased (legacy <c>TeaserSportSpecs.Allow</c>).
/// </summary>
public class TeaserSportRule
{
    public int Id { get; set; }
    public int TeaserSpecId { get; set; }
    public int SportTypeId { get; set; }

    /// <summary><see cref="WagerItemType.Spread"/> or <see cref="WagerItemType.Total"/>.</summary>
    public WagerItemType ItemType { get; set; }
    public decimal Points { get; set; }

    public TeaserSpec TeaserSpec { get; set; } = null!;
    public SportType SportType { get; set; } = null!;
}

/// <summary>The price (American odds) a teaser of <see cref="LegsPicked"/> legs pays when <see cref="LegsWon"/> of them win.</summary>
public class TeaserPayCardEntry
{
    public int Id { get; set; }
    public int TeaserSpecId { get; set; }
    public int LegsPicked { get; set; }
    public int LegsWon { get; set; }
    public decimal Price { get; set; }

    public TeaserSpec TeaserSpec { get; set; } = null!;
}
