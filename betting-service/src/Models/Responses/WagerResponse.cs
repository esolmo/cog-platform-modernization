using BettingService.Entities;

namespace BettingService.Models.Responses;

public class WagerResponse
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public string CustomerLoginName { get; set; } = string.Empty;
    public WagerType WagerType { get; set; }
    public WagerStatus Status { get; set; }
    public decimal RiskAmount { get; set; }
    public decimal WinAmount { get; set; }
    public decimal? ActualPayout { get; set; }
    public string? TicketNumber { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? GradedAt { get; set; }
    public string? GradedBy { get; set; }

    /// <summary>The login that placed the wager (the customer, its agent or a ticket writer).</summary>
    public string? PlacedBy { get; set; }
    /// <summary>Teasers: the tie rule and pay card accepted. Null for other types.</summary>
    public TeaserTermsResponse? Teaser { get; set; }

    /// <summary>If-bets: whether a pushed or no-action leg still plays the next leg.</summary>
    public bool ContinueOnPush { get; set; }
    public List<WagerItemResponse> Items { get; set; } = [];
}

public class WagerItemResponse
{
    public int Id { get; set; }
    public int GamePeriodId { get; set; }

    /// <summary>The leg's position from 1 (an if-bet plays its legs in this order); 0 for legs placed before it was recorded.</summary>
    public int LegNumber { get; set; }
    public string HomeTeam { get; set; } = string.Empty;
    public string AwayTeam { get; set; } = string.Empty;
    public string PeriodDescription { get; set; } = string.Empty;
    public WagerItemType ItemType { get; set; }
    public WagerSide Side { get; set; }
    /// <summary>The leg's price; null for a teaser leg on a market with no posted price.</summary>
    public decimal? LineAtTimeOfWager { get; set; }
    /// <summary>Spread (home team's) or total the leg was accepted at; null for a moneyline.</summary>
    public decimal? PointsAtTimeOfWager { get; set; }
    /// <summary>If-bets: what this leg risks when the chain reaches it. Null for other types.</summary>
    public decimal? RiskAmount { get; set; }

    /// <summary>If-bets: what this leg wins. Null for other types.</summary>
    public decimal? WinAmount { get; set; }
    public WagerItemStatus Status { get; set; }
}
