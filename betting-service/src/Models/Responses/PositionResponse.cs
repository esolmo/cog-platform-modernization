using BettingService.Entities;

namespace BettingService.Models.Responses;

/// <summary>
/// An agent's position on the games its players have open bets on (legacy Agent Position,
/// <c>AgICPositionNew.asp</c>): per game, period, market and side, what the straight bets risk
/// and would win, what the agent wins or loses if that side wins, and how many parlay, teaser and
/// if-bet legs ride on it. Games in start order.
/// </summary>
/// <param name="TotalRisk">What every open bet counted here risks (straights and the rest).</param>
public sealed record PositionResponse(IReadOnlyList<GamePosition> Games, int OpenBets, decimal TotalRisk);

public sealed record GamePosition(
    int GameId,
    string SportName,
    DateTime GameDate,
    string? RotationNumber,
    string HomeTeam,
    string AwayTeam,
    GameStatus Status,
    IReadOnlyList<PeriodPosition> Periods);

public sealed record PeriodPosition(int PeriodId, string Description, int PeriodNumber, IReadOnlyList<MarketPosition> Markets);

/// <summary>One market of a period, both sides always listed (home/away, or over/under).</summary>
public sealed record MarketPosition(WagerItemType ItemType, IReadOnlyList<SidePosition> Sides);

/// <param name="StraightRisk">What the straight bets on this side risk.</param>
/// <param name="StraightToWin">What they would win: the agent pays it if this side wins.</param>
/// <param name="AgentIfWins">
/// The agent's result on this market's straights if this side wins: the other side's stakes
/// less this side's winnings. Positive is a win for the agent.
/// </param>
/// <param name="ParlayLegs">Open parlays with a leg on this side.</param>
/// <param name="TeaserLegs">Open teasers with a leg on this side.</param>
/// <param name="IfBetLegs">Open if-bets and reverses with a leg on this side.</param>
public sealed record SidePosition(
    WagerSide Side,
    int StraightCount,
    decimal StraightRisk,
    decimal StraightToWin,
    decimal AgentIfWins,
    int ParlayLegs,
    int TeaserLegs,
    int IfBetLegs);
