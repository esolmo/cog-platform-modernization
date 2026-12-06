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

    // ── Other types ──────────────────────────────────────────────────────────

    [Theory]
    [InlineData(WagerType.Reverse)]
    [InlineData(WagerType.ActionReverse)]
    public void Reverses_AreNeverDecided_AndHaveNoGradingRules(WagerType type)
    {
        var wager = new Wager { WagerType = type, Items = [new WagerItem { Status = W }] };

        WagerGradingEngine.IsDecided(wager).Should().BeFalse();
        var grade = () => WagerGradingEngine.GradeWager(wager);
        grade.Should().Throw<NotSupportedException>();
    }
}
