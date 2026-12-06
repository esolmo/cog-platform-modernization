using BettingService.Entities;
using BettingService.Services;
using FluentAssertions;

namespace BettingService.Tests;

/// <summary>Teaser and if-bet rules of <see cref="WagerGradingEngine"/>.</summary>
public class TeaserAndIfBetGradingTests
{
    private const WagerItemStatus W = WagerItemStatus.Won, L = WagerItemStatus.Lost,
        P = WagerItemStatus.Push, X = WagerItemStatus.NoAction, Pending = WagerItemStatus.Pending;

    // A common 6-point football card: 2 teams −110, 3 teams +160, 4 teams +260.
    private static readonly List<TeaserPayout> PayCard =
        [new() { Legs = 2, Price = -110m }, new() { Legs = 3, Price = 160m }, new() { Legs = 4, Price = 260m }];

    private static Wager Teaser(TeaserTieRule ties, decimal risk, decimal winAmount, params WagerItemStatus[] legs) => new()
    {
        WagerType = WagerType.Teaser,
        RiskAmount = risk,
        WinAmount = winAmount,
        Teaser = new TeaserTerms { Ties = ties, PayCard = PayCard },
        Items = legs.Select((status, index) => new WagerItem
        {
            LegNumber = index + 1, Status = status, ItemType = WagerItemType.Spread, Side = WagerSide.Home,
            LineAtTimeOfWager = -110m, PointsAtTimeOfWager = 2.5m
        }).ToList()
    };

    // ── Teasers ──────────────────────────────────────────────────────────────

    [Fact]
    public void Teaser_AllLegsWon_PaysThePayCardPrice_NotTheLegsOdds()
    {
        var wager = Teaser(TeaserTieRule.Push, 100m, 160m, W, W, W);

        WagerGradingEngine.GradeWager(wager).Should().Be((WagerStatus.Won, 260m));
    }

    [Fact]
    public void Teaser_AnyLegLost_Loses() =>
        WagerGradingEngine.GradeWager(Teaser(TeaserTieRule.Push, 100m, 160m, W, L, W)).Should().Be((WagerStatus.Lost, 0m));

    [Fact]
    public void Teaser_TiesPush_DropsTheLeg_AndPaysTheSmallerCard()
    {
        // 3 teams with a tie becomes a 2-team teaser at −110: 100 to win 90.90.
        var wager = Teaser(TeaserTieRule.Push, 100m, 160m, W, P, W);

        WagerGradingEngine.GradeWager(wager).Should().Be((WagerStatus.Won, 190.90m));
    }

    [Fact]
    public void Teaser_TiesWin_CountTheLegAsWon() =>
        WagerGradingEngine.GradeWager(Teaser(TeaserTieRule.Win, 100m, 160m, W, P, W)).Should().Be((WagerStatus.Won, 260m));

    [Fact]
    public void Teaser_TiesLose_LosesTheTeaser() =>
        WagerGradingEngine.GradeWager(Teaser(TeaserTieRule.Loss, 100m, 160m, W, P, W)).Should().Be((WagerStatus.Lost, 0m));

    [Theory]
    [InlineData(TeaserTieRule.Push)]
    [InlineData(TeaserTieRule.Win)]
    public void Teaser_NoActionLeg_AlwaysDropsOut(TeaserTieRule ties) =>
        WagerGradingEngine.GradeWager(Teaser(ties, 100m, 160m, W, X, W)).Should().Be((WagerStatus.Won, 190.90m));

    [Fact]
    public void Teaser_DownToOneLeg_HasNoCardPrice_AndReturnsTheStake() =>
        WagerGradingEngine.GradeWager(Teaser(TeaserTieRule.Push, 100m, 90.90m, W, P)).Should().Be((WagerStatus.Push, 100m));

    [Fact]
    public void Teaser_EveryLegPushed_ReturnsTheStake() =>
        WagerGradingEngine.GradeWager(Teaser(TeaserTieRule.Push, 100m, 90.90m, P, X)).Should().Be((WagerStatus.Push, 100m));

    [Fact]
    public void Teaser_NeverPaysMoreThanTheToWinAccepted()
    {
        // The pay card says +160 for 3 teams, but the wager was accepted to win 120 (e.g. a cap).
        WagerGradingEngine.GradeWager(Teaser(TeaserTieRule.Push, 100m, 120m, W, W, W)).Should().Be((WagerStatus.Won, 220m));
    }

    [Fact]
    public void Teaser_WithoutRecordedTerms_IsNoAction()
    {
        var wager = Teaser(TeaserTieRule.Push, 100m, 160m, W, W, W);
        wager.Teaser = null;

        WagerGradingEngine.GradeWager(wager).Should().Be((WagerStatus.NoAction, (decimal?)null));
    }

    [Fact]
    public void Teaser_IsDecidedOnlyWhenEveryLegIsGraded()
    {
        WagerGradingEngine.IsDecided(Teaser(TeaserTieRule.Push, 100m, 160m, L, Pending)).Should().BeFalse();
        WagerGradingEngine.IsDecided(Teaser(TeaserTieRule.Push, 100m, 160m, L, W)).Should().BeTrue();
    }

    // ── If-bets ──────────────────────────────────────────────────────────────

    /// <summary>Legs as (status, risk, win), in play order.</summary>
    private static Wager IfBet(bool continueOnPush, decimal risk, params (WagerItemStatus Status, decimal Risk, decimal Win)[] legs) => new()
    {
        WagerType = WagerType.IfBet,
        RiskAmount = risk,
        WinAmount = legs.Sum(l => l.Win),
        ContinueOnPush = continueOnPush,
        Items = legs.Select((leg, index) => new WagerItem
        {
            LegNumber = index + 1, Status = leg.Status, RiskAmount = leg.Risk, WinAmount = leg.Win,
            ItemType = WagerItemType.Spread, Side = WagerSide.Home, LineAtTimeOfWager = -110m, PointsAtTimeOfWager = -3m
        }).ToList()
    };

    [Fact]
    public void IfBet_BothLegsWin_PaysBothWins() =>
        WagerGradingEngine.GradeWager(IfBet(false, 110m, (W, 110m, 100m), (W, 110m, 100m))).Should().Be((WagerStatus.Won, 310m));

    [Fact]
    public void IfBet_FirstLegLoses_EndsTheChain_AndLosesOnlyItsRisk()
    {
        var wager = IfBet(false, 110m, (L, 110m, 100m), (Pending, 110m, 100m));

        WagerGradingEngine.IsDecided(wager).Should().BeTrue("the second leg is never reached");
        WagerGradingEngine.GradeWager(wager).Should().Be((WagerStatus.Lost, 0m));
        wager.Items.Last().Status.Should().Be(X, "a leg the chain never reached is no action");
    }

    [Fact]
    public void IfBet_ALegGradedBeforeTheChainStoppedAtAnEarlierLeg_HadNoAction()
    {
        // The second leg's game was graded first (a win), then the first leg lost.
        var wager = IfBet(false, 110m, (L, 110m, 100m), (W, 110m, 100m));

        WagerGradingEngine.GradeWager(wager).Should().Be((WagerStatus.Lost, 0m), "the second leg's win never counted");
        wager.Items.OrderBy(i => i.LegNumber).Select(i => i.Status).Should().Equal(L, X);
    }

    [Fact]
    public void IfBet_FirstWinsSecondLoses_NetsTheWinAgainstTheLoss()
    {
        // +100 − 110 = −10: lost, and 100 of the 110 held comes back.
        WagerGradingEngine.GradeWager(IfBet(false, 110m, (W, 110m, 100m), (L, 110m, 100m))).Should().Be((WagerStatus.Lost, 100m));
    }

    [Fact]
    public void IfBet_WaitsForTheNextLegAfterAWin()
    {
        var wager = IfBet(false, 110m, (W, 110m, 100m), (Pending, 110m, 100m));

        WagerGradingEngine.IsDecided(wager).Should().BeFalse();
    }

    [Fact]
    public void IfBet_PushWithoutContinueOnPush_StopsTheChain()
    {
        var wager = IfBet(false, 110m, (P, 110m, 100m), (Pending, 110m, 100m));

        WagerGradingEngine.IsDecided(wager).Should().BeTrue();
        WagerGradingEngine.GradeWager(wager).Should().Be((WagerStatus.Push, 110m));
        wager.Items.Last().Status.Should().Be(X);
    }

    [Fact]
    public void IfBet_PushWithContinueOnPush_PlaysTheNextLeg()
    {
        var wager = IfBet(true, 110m, (P, 110m, 100m), (Pending, 110m, 100m));
        WagerGradingEngine.IsDecided(wager).Should().BeFalse();

        wager.Items.Last().Status = W;
        WagerGradingEngine.GradeWager(wager).Should().Be((WagerStatus.Won, 210m));
    }

    [Fact]
    public void IfBet_NoActionLeg_ContinuesLikeAPush_OnlyWithContinueOnPush()
    {
        WagerGradingEngine.GradeWager(IfBet(true, 110m, (X, 110m, 100m), (L, 110m, 100m))).Should().Be((WagerStatus.Lost, 0m));
        WagerGradingEngine.GradeWager(IfBet(false, 110m, (X, 110m, 100m), (L, 110m, 100m))).Should().Be((WagerStatus.Push, 110m));
    }

    [Fact]
    public void IfBet_PlaysInLegNumberOrder_NotListOrder()
    {
        var wager = IfBet(false, 110m, (W, 110m, 100m), (L, 110m, 100m));
        wager.Items.First().LegNumber = 2;   // the lost leg plays first
        wager.Items.Last().LegNumber = 1;

        WagerGradingEngine.GradeWager(wager).Should().Be((WagerStatus.Lost, 0m));
        wager.Items.First().Status.Should().Be(X, "the chain never reached it, so its win never counted");
    }

    [Fact]
    public void IfBet_WithoutLegAmounts_IsNoAction()
    {
        var wager = IfBet(false, 110m, (W, 110m, 100m), (W, 110m, 100m));
        wager.Items.First().RiskAmount = null;

        WagerGradingEngine.GradeWager(wager).Should().Be((WagerStatus.NoAction, (decimal?)null));
    }

    [Fact]
    public void IfBet_PayoutNeverBelowZero_WhenTheHoldWasTooSmall() =>
        WagerGradingEngine.GradeWager(IfBet(false, 50m, (W, 50m, 45m), (L, 200m, 180m))).Should().Be((WagerStatus.Lost, 0m));

    // ── Reverses ─────────────────────────────────────────────────────────────

    /// <summary>
    /// A reverse risking 110 on each if-bet: leg A wins 143 (+130), leg B and C win 100 (−110).
    /// The wager risks 110 × n·(n−1).
    /// </summary>
    private static Wager Reverse(WagerType type, bool continueOnPush, params WagerItemStatus[] legs)
    {
        decimal[] wins = [143m, 100m, 100m];
        return new Wager
        {
            WagerType = type,
            ContinueOnPush = type == WagerType.ActionReverse || continueOnPush,
            RiskAmount = 110m * legs.Length * (legs.Length - 1),
            Items = legs.Select((status, index) => new WagerItem
            {
                LegNumber = index + 1, Status = status, RiskAmount = 110m, WinAmount = wins[index],
                ItemType = WagerItemType.Spread, Side = WagerSide.Home, LineAtTimeOfWager = -110m, PointsAtTimeOfWager = -3m
            }).ToList()
        };
    }

    [Fact]
    public void Reverse_EveryLegWon_PaysBothIfBets() =>
        // A→B wins 243, B→A wins 243.
        WagerGradingEngine.GradeWager(Reverse(WagerType.Reverse, false, W, W)).Should().Be((WagerStatus.Won, 220m + 486m));

    [Fact]
    public void Reverse_OneLegLost_NetsTheTwoIfBets()
    {
        // A→B: +143 − 110 = +33. B→A: B loses first, −110. Net −77.
        WagerGradingEngine.GradeWager(Reverse(WagerType.Reverse, false, W, L)).Should().Be((WagerStatus.Lost, 143m));
        // A lost, B won: A→B −110; B→A +100 − 110 = −10. Net −120.
        WagerGradingEngine.GradeWager(Reverse(WagerType.ActionReverse, false, L, W)).Should().Be((WagerStatus.Lost, 100m));
    }

    [Fact]
    public void Reverse_EveryLegLost_LosesEveryIfBetsStake() =>
        WagerGradingEngine.GradeWager(Reverse(WagerType.Reverse, false, L, L)).Should().Be((WagerStatus.Lost, 0m));

    [Fact]
    public void WinReverse_StopsAnIfBetOnAPush_ActionReverseGoesOn()
    {
        // Win reverse: A→B stops at A's push (0); B→A wins B (+100) then stops at A. Net +100.
        WagerGradingEngine.GradeWager(Reverse(WagerType.Reverse, false, P, W)).Should().Be((WagerStatus.Won, 320m));
        // A win reverse that continues on push, and an action reverse: A→B +100, B→A +100.
        WagerGradingEngine.GradeWager(Reverse(WagerType.Reverse, true, P, W)).Should().Be((WagerStatus.Won, 420m));
        WagerGradingEngine.GradeWager(Reverse(WagerType.ActionReverse, false, X, W)).Should().Be((WagerStatus.Won, 420m));
    }

    [Fact]
    public void Reverse_EveryLegPushed_ReturnsTheStakes() =>
        WagerGradingEngine.GradeWager(Reverse(WagerType.ActionReverse, false, P, P)).Should().Be((WagerStatus.Push, 220m));

    [Fact]
    public void ThreeLegReverse_PlaysAllSixIfBets()
    {
        WagerGradingEngine.GradeWager(Reverse(WagerType.Reverse, false, W, W, W)).Should().Be((WagerStatus.Won, 660m + 1372m));

        // C lost. A→B +243, B→A +243, A→C +33, B→C −10, C→A −110, C→B −110: net +289.
        WagerGradingEngine.GradeWager(Reverse(WagerType.Reverse, false, W, W, L)).Should().Be((WagerStatus.Won, 660m + 289m));
    }

    [Fact]
    public void Reverse_IsDecidedOnlyWhenEveryLegIs_AndEveryLegKeepsItsResult()
    {
        var waiting = Reverse(WagerType.Reverse, false, L, Pending);
        WagerGradingEngine.IsDecided(waiting).Should().BeFalse("every leg starts an if-bet, so a lost first leg decides nothing");
        WagerGradingEngine.GradeWager(waiting).Should().Be((WagerStatus.NoAction, (decimal?)null));

        var decided = Reverse(WagerType.Reverse, false, L, W);
        WagerGradingEngine.IsDecided(decided).Should().BeTrue();
        WagerGradingEngine.GradeWager(decided);
        decided.Items.Select(i => i.Status).Should().Equal(L, W);
    }

    [Fact]
    public void Reverse_WithoutLegAmounts_IsNoAction()
    {
        var wager = Reverse(WagerType.ActionReverse, false, W, W);
        wager.Items.First().WinAmount = null;

        WagerGradingEngine.GradeWager(wager).Should().Be((WagerStatus.NoAction, (decimal?)null));
    }

    // ── Other types ──────────────────────────────────────────────────────────

    [Fact]
    public void AnUndefinedType_IsNeverDecided_AndHasNoGradingRules()
    {
        var wager = new Wager { WagerType = (WagerType)99, Items = [new WagerItem { Status = W }] };

        WagerGradingEngine.IsDecided(wager).Should().BeFalse();
        var grade = () => WagerGradingEngine.GradeWager(wager);
        grade.Should().Throw<NotSupportedException>();
    }
}
