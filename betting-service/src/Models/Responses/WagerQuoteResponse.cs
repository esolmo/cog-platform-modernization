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
    public List<WagerQuoteItemResponse> Items { get; set; } = [];
}

public class WagerQuoteItemResponse
{
    public int GamePeriodId { get; set; }
    public WagerItemType ItemType { get; set; }
    public WagerSide Side { get; set; }
    public decimal LineAtTimeOfWager { get; set; }
    public decimal? PointsAtTimeOfWager { get; set; }
}
