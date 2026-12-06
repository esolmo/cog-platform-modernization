using BettingService.Entities;

namespace BettingService.Services;

/// <summary>
/// Prices wagers from the posted lines (American odds). Pure and stateless.
/// <list type="bullet">
///   <item>A leg is accepted only on a market that is offered and has a price; there are no
///         default prices (previously an unpriced moneyline was accepted at 0).</item>
///   <item>Straight: win = risk × profit factor of the line.</item>
///   <item>Parlay: win = risk × (product of the legs' decimal odds − 1), so the stake is not
///         counted as winnings and each leg's own price is used.</item>
///   <item>Teaser / if-bet / reverse are not priced yet and are refused rather than accepted
///         with a placeholder win amount.</item>
/// </list>
/// </summary>
public static class WagerPricing
{
    /// <remarks>
    /// Before adding a type, give it a maximum in <c>WagerService.ValidateWagerLimits</c>.
    /// Reverses have none: accounts-service's limits have no reverse field yet (finding #20).
    /// A unit test fails for a supported type that has no maximum.
    /// </remarks>
    public static readonly IReadOnlySet<WagerType> SupportedWagerTypes =
        new HashSet<WagerType> { WagerType.Straight, WagerType.Parlay };

    /// <summary>The price (American odds) for a leg, or an error when the market is not available.</summary>
    public static (decimal? Line, string? Error) GetLine(LineSet lineSet, WagerItemType itemType, WagerSide side)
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
            return (null, $"{itemType} has no valid price for this game.");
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

    /// <summary>American odds → decimal odds (stake included), e.g. −110 → 1.9091, +150 → 2.5.</summary>
    public static decimal ToDecimalOdds(decimal americanLine) =>
        americanLine < 0 ? 1m + 100m / Math.Abs(americanLine) : 1m + americanLine / 100m;

    /// <summary>Amount won (excluding the returned stake), rounded to cents.</summary>
    public static decimal CalculateWinAmount(WagerType wagerType, decimal riskAmount, IReadOnlyList<decimal> legLines)
    {
        if (!SupportedWagerTypes.Contains(wagerType))
            throw new NotSupportedException($"{wagerType} wagers are not supported.");
        if (legLines.Count == 0)
            throw new ArgumentException("At least one leg is required.", nameof(legLines));

        var decimalOdds = legLines.Aggregate(1m, (product, line) => product * ToDecimalOdds(line));
        return Math.Round(riskAmount * (decimalOdds - 1m), 2, MidpointRounding.ToZero);
    }
}
