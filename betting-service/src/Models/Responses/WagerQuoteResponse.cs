using BettingService.Entities;

namespace BettingService.Models.Responses;

/// <summary>
/// What placing a wager now would accept: each leg's price and points at the lines the customer's
/// agent offers, and the to-win. Nothing is placed or held; lines can still move before placing.
/// </summary>
public class WagerQuoteResponse
{
    public int CustomerId { get; set; }
    public WagerType WagerType { get; set; }
    public decimal RiskAmount { get; set; }
    public decimal WinAmount { get; set; }
    /// <summary>Teasers: the tie rule and pay card accepted. Null for other types.</summary>
    public TeaserTermsResponse? Teaser { get; set; }

    /// <summary>If-bets: whether a pushed or no-action leg still plays the next leg.</summary>
    public bool ContinueOnPush { get; set; }
    public List<WagerQuoteItemResponse> Items { get; set; } = [];
}

public class WagerQuoteItemResponse
{
    public int GamePeriodId { get; set; }
    public WagerItemType ItemType { get; set; }
    public WagerSide Side { get; set; }
    /// <summary>The leg's price; null for a teaser leg on a market with no posted price.</summary>
    public decimal? LineAtTimeOfWager { get; set; }
    /// <summary>The points accepted: for a teaser leg, the teased points it is graded at.</summary>
    public decimal? PointsAtTimeOfWager { get; set; }
    /// <summary>If-bets: what this leg risks when the chain reaches it. Null for other types.</summary>
    public decimal? RiskAmount { get; set; }

    /// <summary>If-bets: what this leg wins. Null for other types.</summary>
    public decimal? WinAmount { get; set; }
}
