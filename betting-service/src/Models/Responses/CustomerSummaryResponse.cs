namespace BettingService.Models.Responses;

/// <summary>A customer a wager can be taken for. <c>Id</c> and <c>AgentId</c> are accounts-service ids.</summary>
public sealed record CustomerSummaryResponse(int Id, string LoginName, int AgentId, string Status, bool CanWager);
