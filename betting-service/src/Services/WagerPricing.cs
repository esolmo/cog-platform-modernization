using BettingService.Entities;

namespace BettingService.Services;

/// <summary>
/// Prices wagers from the posted lines (American odds). Pure and stateless.
/// <list type="bullet">
///   <item>A leg is accepted only on a market that is offered and has a price; there are no
///         default prices (previously an unpriced moneyline was accepted at 0). A teaser leg needs
///         the points but not the price: a teaser pays from its pay card (legacy BetMaker teased
///         spreads and totals whatever their juice).</item>
///   <item>Straight: win = risk × profit factor of the line.</item>
///   <item>Parlay: win = risk × (product of the legs' decimal odds − 1), so the stake is not
///         counted as winnings and each leg's own price is used.</item>
///   <item>If-bet: every leg risks the stake and wins its straight price; the to-win is the sum,
///         what the chain pays when every leg wins.</item>
///   <item>Teaser: each leg's points move in the bettor's favour by the teaser's points for the
///         sport (<see cref="TeasePoints"/>), and the price is the teaser's pay card for the number
///         of legs (<see cref="CalculateTeaserWinAmount"/>), not the legs' odds.</item>
///   <item>Reverse (and action reverse): n legs are played as every ordered pair, n·(n−1)
///         two-leg if-bets, each risking the stake (legacy <c>calculateARCombinations*</c>, which
///         counted the C(n,2) pairs twice). Each leg wins its straight price; the to-win is what every
///         if-bet pays when all legs win, 2·(n−1)·Σ legs' wins (<see cref="CalculateReverseWinAmount"/>),
///         and the hold is stake · n·(n−1) (<see cref="ReverseIfBetCount"/>).</item>
/// </list>
/// </summary>
public static class WagerPricing
{
    /// <remarks>
    /// Before adding a type, give it a maximum in <c>WagerService.ValidateWagerLimits</c>.
    /// Reverses have none: accounts-service's limits have no reverse field yet (finding #20).
    /// A unit test fails for a supported type that has no maximum.
    /// </remarks>
    public static readonly IReadOnlySet<WagerType> SupportedWagerTypes = new HashSet<WagerType>
    {
        WagerType.Straight, WagerType.Parlay, WagerType.Teaser, WagerType.IfBet, WagerType.Reverse, WagerType.ActionReverse
    };

    /// <summary>A reverse or action reverse: legs played as every ordered pair of if-bets.</summary>
    public static bool IsReverse(WagerType type) => type is WagerType.Reverse or WagerType.ActionReverse;

    /// <summary>How many two-leg if-bets a reverse of <paramref name="legs"/> legs is: every ordered pair.</summary>
    public static int ReverseIfBetCount(int legs) => legs * (legs - 1);

    /// <summary>
    /// What a reverse wins when every leg wins: each ordered pair's if-bet wins both legs, so each
    /// leg's straight win counts once per pair it is in, 2·(n−1) times.
    /// </summary>
    public static decimal CalculateReverseWinAmount(decimal stakePerIfBet, IReadOnlyList<decimal> legLines)
    {
        if (legLines.Count < 2)
            throw new ArgumentException("A reverse needs at least two legs.", nameof(legLines));
        return 2 * (legLines.Count - 1) * legLines.Sum(line => StraightWinAmount(stakePerIfBet, line));
    }

    /// <summary>The price (American odds) for a leg, or an error when the market is not available.</summary>
    /// <param name="lineSet">The lines offered.</param>
    /// <param name="itemType">The market.</param>
    /// <param name="side">The side taken.</param>
    /// <param name="requirePrice">
    /// False for a teaser leg: the market must be offered, but a missing or invalid price is
    /// returned as null instead of refusing the leg.
    /// </param>
    public static (decimal? Line, string? Error) GetLine(LineSet lineSet, WagerItemType itemType, WagerSide side,
        bool requirePrice = true)
    {
        var (offered, price, sideIsValid) = itemType switch
        {
            WagerItemType.Spread => (lineSet.OfferingSpread && lineSet.Spread.HasValue,
                                     lineSet.SpreadJuice,
                                     side is WagerSide.Home or WagerSide.Away),
            WagerItemType.MoneyLine => (lineSet.OfferingMoneyLine,
                                        side == WagerSide.Home ? lineSet.HomeMoneyLine : lineSet.AwayMoneyLine,
                                        side is WagerSide.Home or WagerSide.Away),
            WagerItemType.Total => (lineSet.OfferingTotal && lineSet.Total.HasValue,
                                    side == WagerSide.Over ? lineSet.OverJuice : lineSet.UnderJuice,
                                    side is WagerSide.Over or WagerSide.Under),
            _ => (false, (decimal?)null, false)
        };

        if (!sideIsValid)
            return (null, $"Side {side} is not valid for a {itemType} wager.");
        if (!offered)
            return (null, $"{itemType} is not offered for this game.");
        if (price is not { } line || !IsValidAmericanOdds(line))
            return requirePrice ? (null, $"{itemType} has no valid price for this game.") : (null, null);
        return (line, null);
    }

    /// <summary>
    /// The points a leg is accepted at, recorded with the wager so grading never reads a line that
    /// moved afterwards: the home team's spread, the total, or null for a moneyline.
    /// </summary>
    public static decimal? GetPoints(LineSet lineSet, WagerItemType itemType) => itemType switch
    {
        WagerItemType.Spread => lineSet.Spread,
        WagerItemType.Total  => lineSet.Total,
        _                    => null
    };

    public static bool IsValidAmericanOdds(decimal line) => line <= -100 || line >= 100;

    /// <summary>The lines a customer of <paramref name="agentId"/> is offered, from that agent's own shade only.</summary>
    public static LineSet ForAgent(LineSet lineSet, int agentId) => ForAgent(lineSet, [agentId]);

    /// <summary>
    /// The lines a customer is offered: the posted line set with the shade (legacy LinesManager
    /// shades) of the nearest agent in <paramref name="agentChain"/> that has one. The chain is the
    /// customer's agent, then its parent, up to the master agent, so an agent without a shade
    /// inherits its parent's (legacy copied an agent's shade setup down to its customers). The
    /// nearest shade applies whole; shades are not added up. The spread adjustment moves the home
    /// team's spread, the total adjustment the total, and the moneyline adjustments move each price
    /// by cents (<see cref="ShiftAmericanOdds"/>). Juice is not shaded. Without a shade in the chain
    /// the posted values are returned unchanged. The result is a detached copy: never add it to the context.
    /// </summary>
    /// <param name="lineSet">The posted line set, with <see cref="LineSet.Shades"/> loaded (at least the chain's).</param>
    /// <param name="agentChain">The customer's agent first, then each agent above it.</param>
    public static LineSet ForAgent(LineSet lineSet, IReadOnlyList<int> agentChain)
    {
        var shade = agentChain
            .Select(agentId => lineSet.Shades.FirstOrDefault(s => s.AgentId == agentId))
            .FirstOrDefault(s => s is not null);
        return new LineSet
        {
            Id                = lineSet.Id,
            GamePeriodId      = lineSet.GamePeriodId,
            Spread            = lineSet.Spread + (shade?.SpreadAdjustment ?? 0m),
            SpreadJuice       = lineSet.SpreadJuice,
            HomeMoneyLine     = ShiftAmericanOdds(lineSet.HomeMoneyLine, shade?.HomeMoneyLineAdjustment),
            AwayMoneyLine     = ShiftAmericanOdds(lineSet.AwayMoneyLine, shade?.AwayMoneyLineAdjustment),
            Total             = lineSet.Total + (shade?.TotalAdjustment ?? 0m),
            OverJuice         = lineSet.OverJuice,
            UnderJuice        = lineSet.UnderJuice,
            OfferingSpread    = lineSet.OfferingSpread,
            OfferingMoneyLine = lineSet.OfferingMoneyLine,
            OfferingTotal     = lineSet.OfferingTotal,
            LastModified      = lineSet.LastModified,
            ModifiedBy        = lineSet.ModifiedBy
        };
    }

    /// <summary>
    /// Moves an American price by <paramref name="cents"/>, counting across the gap between −100
    /// and +100 the way a line moves: −110 +5 → −105, −105 +10 → +105, +105 −10 → −105. Positive
    /// cents pay the bettor more. Null stays null; an invalid price is returned unchanged.
    /// </summary>
    public static decimal? ShiftAmericanOdds(decimal? line, decimal? cents)
    {
        if (line is not { } price || cents is not { } shift || shift == 0 || !IsValidAmericanOdds(price))
            return line;
        var fromEven = price < 0 ? price + 100m : price - 100m;   // −110 → −10, +110 → +10, ±100 → 0
        var moved = fromEven + shift;
        return moved < 0 ? moved - 100m : moved + 100m;
    }

    /// <summary>American odds → decimal odds (stake included), e.g. −110 → 1.9091, +150 → 2.5.</summary>
    public static decimal ToDecimalOdds(decimal americanLine) =>
        americanLine < 0 ? 1m + 100m / Math.Abs(americanLine) : 1m + americanLine / 100m;

    /// <summary>
    /// Amount won (excluding the returned stake), rounded to cents: a straight or parlay at its
    /// legs' prices, an if-bet as the sum of its legs' straight wins. A teaser is paid from its pay
    /// card, not its legs' prices: use <see cref="CalculateTeaserWinAmount"/>.
    /// </summary>
    public static decimal CalculateWinAmount(WagerType wagerType, decimal riskAmount, IReadOnlyList<decimal> legLines)
    {
        if (wagerType == WagerType.Teaser)
            throw new ArgumentException("A teaser is paid from its pay card: use CalculateTeaserWinAmount.", nameof(wagerType));
        if (IsReverse(wagerType))
            throw new ArgumentException("A reverse is every ordered pair of if-bets: use CalculateReverseWinAmount.", nameof(wagerType));
        if (!SupportedWagerTypes.Contains(wagerType))
            throw new NotSupportedException($"{wagerType} wagers are not supported.");
        if (legLines.Count == 0)
            throw new ArgumentException("At least one leg is required.", nameof(legLines));

        if (wagerType == WagerType.IfBet)
            return legLines.Sum(line => StraightWinAmount(riskAmount, line));

        var decimalOdds = legLines.Aggregate(1m, (product, line) => product * ToDecimalOdds(line));
        return Math.Round(riskAmount * (decimalOdds - 1m), 2, MidpointRounding.ToZero);
    }

    /// <summary>What <paramref name="riskAmount"/> wins at one price, rounded toward zero to cents.</summary>
    public static decimal StraightWinAmount(decimal riskAmount, decimal americanLine) =>
        Math.Round(riskAmount * (ToDecimalOdds(americanLine) - 1m), 2, MidpointRounding.ToZero);

    /// <summary>What a teaser wins at its pay card price (American odds) when every leg wins.</summary>
    public static decimal CalculateTeaserWinAmount(decimal riskAmount, decimal payCardPrice)
    {
        if (!IsValidAmericanOdds(payCardPrice))
            throw new ArgumentOutOfRangeException(nameof(payCardPrice), payCardPrice, "Not American odds.");
        return StraightWinAmount(riskAmount, payCardPrice);
    }

    /// <summary>
    /// A teased leg's points, moved by <paramref name="teaserPoints"/> in the bettor's favour.
    /// Spreads are the home team's: the home side gets more points (−7 → −1 teased 6), the away
    /// side gives the home team fewer (−7 → −13, i.e. away +13). An over is teased down, an under up.
    /// </summary>
    public static decimal TeasePoints(decimal points, WagerSide side, decimal teaserPoints) => side switch
    {
        WagerSide.Home  => points + teaserPoints,
        WagerSide.Away  => points - teaserPoints,
        WagerSide.Over  => points - teaserPoints,
        WagerSide.Under => points + teaserPoints,
        _ => throw new ArgumentOutOfRangeException(nameof(side), side, null)
    };
}
