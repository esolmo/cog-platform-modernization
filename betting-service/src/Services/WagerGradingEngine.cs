using BettingService.Entities;

namespace BettingService.Services;

/// <summary>
/// Pure, stateless grading calculations. Made internal so unit tests can reach them directly.
/// </summary>
internal static class WagerGradingEngine
{
    /// <summary>
    /// Grades one leg. <paramref name="points"/> is the spread or total recorded when the wager was
    /// placed (<see cref="WagerItem.PointsAtTimeOfWager"/>). A spread or total leg without them
    /// cannot be graded fairly and is no action (the stake is returned), never graded at 0.
    /// </summary>
    internal static WagerItemStatus GradeItem(
        WagerItemType type, WagerSide side, int homeScore, int awayScore, decimal? points)
        => (type, points) switch
        {
            (WagerItemType.Spread, { } spread) => GradeSpread(side, homeScore, awayScore, spread),
            (WagerItemType.Total,  { } total)  => GradeTotal(side, homeScore, awayScore, total),
            (WagerItemType.MoneyLine, _)       => GradeMoneyLine(side, homeScore, awayScore),
            _                                  => WagerItemStatus.NoAction
        };

    // coverMargin > 0 → home covered; < 0 → away covered; = 0 → push
    // spread is stored as the home team's line (negative = home favourite)
    internal static WagerItemStatus GradeSpread(WagerSide side, int homeScore, int awayScore, decimal spread)
    {
        var coverMargin = homeScore - awayScore + spread;
        return side switch
        {
            WagerSide.Home => coverMargin > 0 ? WagerItemStatus.Won
                            : coverMargin < 0 ? WagerItemStatus.Lost
                            : WagerItemStatus.Push,
            WagerSide.Away => coverMargin < 0 ? WagerItemStatus.Won
                            : coverMargin > 0 ? WagerItemStatus.Lost
                            : WagerItemStatus.Push,
            _              => WagerItemStatus.NoAction
        };
    }

    internal static WagerItemStatus GradeMoneyLine(WagerSide side, int homeScore, int awayScore)
    {
        var diff = homeScore - awayScore;
        return side switch
        {
            WagerSide.Home => diff > 0 ? WagerItemStatus.Won : diff < 0 ? WagerItemStatus.Lost : WagerItemStatus.Push,
            WagerSide.Away => diff < 0 ? WagerItemStatus.Won : diff > 0 ? WagerItemStatus.Lost : WagerItemStatus.Push,
            _              => WagerItemStatus.NoAction
        };
    }

    internal static WagerItemStatus GradeTotal(WagerSide side, int homeScore, int awayScore, decimal total)
    {
        var combined = (decimal)(homeScore + awayScore);
        return side switch
        {
            WagerSide.Over  => combined > total ? WagerItemStatus.Won : combined < total ? WagerItemStatus.Lost : WagerItemStatus.Push,
            WagerSide.Under => combined < total ? WagerItemStatus.Won : combined > total ? WagerItemStatus.Lost : WagerItemStatus.Push,
            _               => WagerItemStatus.NoAction
        };
    }

    internal static (WagerStatus Status, decimal? Payout) GradeWager(Wager wager)
        => wager.WagerType switch
        {
            WagerType.Parlay or WagerType.Teaser => GradeParlay(wager),
            _                                     => GradeStraight(wager)
        };

    internal static (WagerStatus, decimal?) GradeStraight(Wager wager)
    {
        var item = wager.Items.First();
        return item.Status switch
        {
            WagerItemStatus.Won  => (WagerStatus.Won,  wager.RiskAmount + wager.WinAmount),
            WagerItemStatus.Push => (WagerStatus.Push, wager.RiskAmount),
            WagerItemStatus.Lost => (WagerStatus.Lost, 0m),
            _                    => (WagerStatus.NoAction, null)
        };
    }

    internal static (WagerStatus, decimal?) GradeParlay(Wager wager)
    {
        var items = wager.Items;

        // Any unresolved item → no-action (shouldn't reach here under normal flow)
        if (items.Any(i => i.Status == WagerItemStatus.Pending))
            return (WagerStatus.NoAction, null);

        // Any loss → parlay lost
        if (items.Any(i => i.Status == WagerItemStatus.Lost))
            return (WagerStatus.Lost, 0m);

        var winningItems = items.Where(i => i.Status == WagerItemStatus.Won).ToList();

        // All legs pushed → return stake
        if (winningItems.Count == 0)
            return (WagerStatus.Push, wager.RiskAmount);

        // Compound the prices of the legs that won (pushed and no-action legs drop out), rounded
        // toward zero like the to-win quoted at placement (WagerPricing.CalculateWinAmount).
        var oddsProduct = winningItems.Aggregate(1m,
            (product, item) => product * WagerPricing.ToDecimalOdds(item.LineAtTimeOfWager));
        var won = Math.Round(wager.RiskAmount * (oddsProduct - 1m), 2, MidpointRounding.ToZero);

        // Never pay more than the to-win accepted: placement may have capped it at the customer's
        // maximum parlay payout (WagerService.CapParlayWin).
        won = Math.Min(won, wager.WinAmount);

        return (WagerStatus.Won, wager.RiskAmount + won);
    }
}
