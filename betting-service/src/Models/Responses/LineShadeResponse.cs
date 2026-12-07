namespace BettingService.Models.Responses;

/// <summary>One agent's own shade on a period's lines (adjustments as in <c>ApplyShadeRequest</c>).</summary>
public sealed record LineShadeResponse(
    int AgentId,
    decimal? SpreadAdjustment,
    decimal? HomeMoneyLineAdjustment,
    decimal? AwayMoneyLineAdjustment,
    decimal? TotalAdjustment);
