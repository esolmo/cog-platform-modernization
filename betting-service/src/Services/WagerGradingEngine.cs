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

    /// <summary>
    /// Grades a wager whose result is decided (<see cref="IsDecided"/>). Payout is what is returned
    /// to the customer, stake included (null: no action, the hold is released).
    /// </summary>
    internal static (WagerStatus Status, decimal? Payout) GradeWager(Wager wager)
        => wager.WagerType switch
        {
            WagerType.Straight => GradeStraight(wager),
            WagerType.Parlay   => GradeParlay(wager),
            WagerType.Teaser   => GradeTeaser(wager),
            WagerType.IfBet    => GradeIfBet(wager),
            WagerType.Reverse or WagerType.ActionReverse => GradeReverse(wager),
            _ => throw new NotSupportedException($"{wager.WagerType} wagers have no grading rules.")
        };

    /// <summary>
    /// Whether the wager's result is known. Most wagers need every leg graded; an if-bet is decided
    /// as soon as its chain stops (a loss, or a push without <see cref="Wager.ContinueOnPush"/>),
    /// even while later legs are pending. A reverse needs every leg: each one starts an if-bet.
    /// </summary>
    internal static bool IsDecided(Wager wager) => wager.WagerType switch
    {
        WagerType.IfBet => WalkIfBet(wager).Decided,
        WagerType.Straight or WagerType.Parlay or WagerType.Teaser or WagerType.Reverse or WagerType.ActionReverse =>
            wager.Items.All(i => i.Status != WagerItemStatus.Pending),
        _ => false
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
            (product, item) => product * WagerPricing.ToDecimalOdds(item.LineAtTimeOfWager
                ?? throw new InvalidOperationException($"Parlay leg {item.Id} has no price; only a teaser leg can be unpriced.")));
        var won = Math.Round(wager.RiskAmount * (oddsProduct - 1m), 2, MidpointRounding.ToZero);

        // Never pay more than the to-win accepted: placement may have capped it at the customer's
        // maximum parlay payout (WagerService.CapParlayWin).
        won = Math.Min(won, wager.WinAmount);

        return (WagerStatus.Won, wager.RiskAmount + won);
    }

    /// <summary>
    /// A teaser: every leg is graded at its teased points (<see cref="WagerItem.PointsAtTimeOfWager"/>),
    /// and the price comes from the pay card accepted with the wager, not from the legs' odds.
    /// <list type="bullet">
    ///   <item>Any lost leg loses the teaser.</item>
    ///   <item>A leg landing on its number follows <see cref="TeaserTerms.Ties"/>: Push drops it
    ///         (the teaser is paid for one leg fewer), Win counts it as won, Loss loses the teaser.</item>
    ///   <item>No-action legs drop out.</item>
    ///   <item>Paid at the pay card price for the legs left, rounded toward zero like a quote and never
    ///         more than the to-win accepted. With no pay card price for that many legs (a two-team
    ///         teaser down to one leg) or no legs left, the stake is returned (push).</item>
    ///   <item>A teaser without recorded terms is no action: it cannot be priced fairly.</item>
    /// </list>
    /// </summary>
    internal static (WagerStatus, decimal?) GradeTeaser(Wager wager)
    {
        if (wager.Teaser is not { } terms || wager.Items.Any(i => i.Status == WagerItemStatus.Pending))
            return (WagerStatus.NoAction, null);

        var legsWon = 0;
        foreach (var item in wager.Items)
        {
            switch (item.Status)
            {
                case WagerItemStatus.Lost:
                    return (WagerStatus.Lost, 0m);
                case WagerItemStatus.Won:
                    legsWon++;
                    break;
                case WagerItemStatus.Push when terms.Ties == TeaserTieRule.Loss:
                    return (WagerStatus.Lost, 0m);
                case WagerItemStatus.Push when terms.Ties == TeaserTieRule.Win:
                    legsWon++;
                    break;
            }
        }

        var price = terms.PayCard.FirstOrDefault(p => p.Legs == legsWon)?.Price;
        if (legsWon == 0 || price is not { } americanOdds || !WagerPricing.IsValidAmericanOdds(americanOdds))
            return (WagerStatus.Push, wager.RiskAmount);

        var won = Math.Round(wager.RiskAmount * (WagerPricing.ToDecimalOdds(americanOdds) - 1m), 2, MidpointRounding.ToZero);
        return (WagerStatus.Won, wager.RiskAmount + Math.Min(won, wager.WinAmount));
    }

    /// <summary>
    /// An if-bet: the legs play in <see cref="WagerItem.LegNumber"/> order, each risking its own
    /// <see cref="WagerItem.RiskAmount"/> to win its <see cref="WagerItem.WinAmount"/>. A win activates
    /// the next leg; a loss ends the chain; a push or no-action leg continues it only with
    /// <see cref="Wager.ContinueOnPush"/>. The result is the sum won minus the sum lost (legacy
    /// <c>Fss_GetIfBetsToGrade</c>): won if positive, lost if negative, push if zero. Legs the chain
    /// never reached are set to no action, including one whose game was graded before the chain
    /// stopped (its result never counted). An if-bet whose legs have no amounts is no action.
    /// </summary>
    internal static (WagerStatus, decimal?) GradeIfBet(Wager wager)
    {
        var chain = WalkIfBet(wager);
        if (!chain.Decided || chain.Net is not { } net)
            return (WagerStatus.NoAction, null);

        foreach (var unreached in chain.Unreached)
            unreached.Status = WagerItemStatus.NoAction;

        var status = net > 0 ? WagerStatus.Won : net < 0 ? WagerStatus.Lost : WagerStatus.Push;
        // Placement holds the most the chain can lose; a payout below zero would mean it did not.
        return (status, Math.Max(0m, wager.RiskAmount + net));
    }

    /// <summary>
    /// A reverse (legacy action reverse): every ordered pair of legs is a two-leg if-bet, each
    /// risking its first leg's stake (<see cref="WagerItem.RiskAmount"/>) and graded like
    /// <see cref="GradeIfBet"/>. An action reverse continues on a push or no action; a win reverse
    /// only with <see cref="Wager.ContinueOnPush"/>. The result is the sum of the if-bets' nets:
    /// won if positive, lost if negative, push if zero. Every leg starts an if-bet, so every leg has
    /// action and keeps its result. A reverse whose legs have no amounts is no action.
    /// </summary>
    internal static (WagerStatus, decimal?) GradeReverse(Wager wager)
    {
        var legs = wager.Items.OrderBy(i => i.LegNumber).ThenBy(i => i.Id).ToList();
        if (legs.Count < 2 || legs.Any(l => l.Status == WagerItemStatus.Pending))
            return (WagerStatus.NoAction, null);

        var continueOnPush = wager.WagerType == WagerType.ActionReverse || wager.ContinueOnPush;
        var net = 0m;
        foreach (var first in legs)
        foreach (var second in legs)
        {
            if (ReferenceEquals(first, second)) continue;
            var chain = WalkChain([first, second], continueOnPush);
            if (chain.Net is not { } chainNet)
                return (WagerStatus.NoAction, null);
            net += chainNet;
        }

        var status = net > 0 ? WagerStatus.Won : net < 0 ? WagerStatus.Lost : WagerStatus.Push;
        return (status, Math.Max(0m, wager.RiskAmount + net));
    }

    private sealed record IfBetChain(bool Decided, decimal? Net, IReadOnlyList<WagerItem> Unreached);

    private static IfBetChain WalkIfBet(Wager wager) =>
        WalkChain(wager.Items.OrderBy(i => i.LegNumber).ThenBy(i => i.Id).ToList(), wager.ContinueOnPush);

    /// <summary>Plays <paramref name="legs"/> in order as one if-bet chain.</summary>
    private static IfBetChain WalkChain(IReadOnlyList<WagerItem> legs, bool continueOnPush)
    {
        if (legs.Any(l => l.RiskAmount is null || l.WinAmount is null))
            return new IfBetChain(legs.All(l => l.Status != WagerItemStatus.Pending), null, []);

        var net = 0m;
        for (var index = 0; index < legs.Count; index++)
        {
            var leg = legs[index];
            var continues = leg.Status switch
            {
                WagerItemStatus.Pending  => (bool?)null,
                WagerItemStatus.Won      => true,
                WagerItemStatus.Lost     => false,
                _                        => continueOnPush   // Push, NoAction
            };
            if (continues is null)
                return new IfBetChain(false, null, []);

            if (leg.Status == WagerItemStatus.Won)  net += leg.WinAmount!.Value;
            if (leg.Status == WagerItemStatus.Lost) net -= leg.RiskAmount!.Value;
            // Every later leg had no action, even one whose game was graded first (out of order).
            if (continues == false)
                return new IfBetChain(true, net, legs.Skip(index + 1).ToList());
        }
        return new IfBetChain(true, net, []);
    }
}
