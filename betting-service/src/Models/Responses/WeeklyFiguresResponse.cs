namespace BettingService.Models.Responses;

/// <summary>
/// An agent's weekly figures (legacy <c>AgICCustDailyFigure.asp</c>): what each player won or lost
/// on each day of the period, by when the bets were graded, in the agent's time zone. A win is
/// positive for the player (a loss for the agent), as the legacy grid shows it.
/// </summary>
/// <param name="Days">The local dates of the period, in order; every list of days lines up with it.</param>
/// <param name="Players">Players with a graded or an open bet, by agent then login.</param>
/// <param name="DayTotals">All players' result on each day.</param>
/// <param name="PendingRisk">What every listed player's open bets risk now.</param>
public sealed record WeeklyFiguresResponse(
    DateTimeOffset From,
    DateTimeOffset To,
    string TimeZone,
    IReadOnlyList<DateOnly> Days,
    IReadOnlyList<PlayerFigures> Players,
    IReadOnlyList<decimal> DayTotals,
    decimal Total,
    decimal PendingRisk);

/// <param name="Days">The player's result on each day of <see cref="WeeklyFiguresResponse.Days"/>.</param>
/// <param name="SettledCount">Bets graded in the period.</param>
/// <param name="PendingRisk">What the player's open bets risk now (whenever placed).</param>
public sealed record PlayerFigures(
    int CustomerId,
    string LoginName,
    int AgentId,
    IReadOnlyList<decimal> Days,
    decimal Total,
    int SettledCount,
    decimal PendingRisk,
    int PendingCount);
