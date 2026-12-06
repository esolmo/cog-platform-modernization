using BettingService.Services;
using BettingService.Entities;
using FluentAssertions;

namespace BettingService.Tests;

public class WagerGradingEngineTests
{
    // ── GradeSpread ──────────────────────────────────────────────────────────

    [Fact]
    public void GradeSpread_HomeFavourite_HomeCovers_ReturnsWon()
    {
        // spread = -3.5 → home -3.5 → home must win by more than 3.5
        var result = WagerGradingEngine.GradeSpread(WagerSide.Home, homeScore: 31, awayScore: 24, spread: -3.5m);
        result.Should().Be(WagerItemStatus.Won);
    }

    [Fact]
    public void GradeSpread_HomeFavourite_HomeFailsToCover_ReturnsLost()
    {
        var result = WagerGradingEngine.GradeSpread(WagerSide.Home, homeScore: 27, awayScore: 24, spread: -3.5m);
        result.Should().Be(WagerItemStatus.Lost);
    }

    [Fact]
    public void GradeSpread_HomeFavourite_AwayCovers_ReturnsAwayWon()
    {
        var result = WagerGradingEngine.GradeSpread(WagerSide.Away, homeScore: 27, awayScore: 24, spread: -3.5m);
        result.Should().Be(WagerItemStatus.Won);
    }

    [Fact]
    public void GradeSpread_ExactWholePointSpread_Push()
    {
        // spread = -3 and home wins by exactly 3 → push for both sides
        var resultHome = WagerGradingEngine.GradeSpread(WagerSide.Home, homeScore: 27, awayScore: 24, spread: -3m);
        var resultAway = WagerGradingEngine.GradeSpread(WagerSide.Away, homeScore: 27, awayScore: 24, spread: -3m);
        resultHome.Should().Be(WagerItemStatus.Push);
        resultAway.Should().Be(WagerItemStatus.Push);
    }

    // ── GradeItem: the points recorded with the wager ────────────────────────

    [Theory]
    [InlineData(-3.5, WagerItemStatus.Won)]   // home by 6 covers −3.5
    [InlineData(-7.5, WagerItemStatus.Lost)]  // but not −7.5
    [InlineData(-6.0, WagerItemStatus.Push)]
    public void GradeItem_Spread_UsesThePointsGiven(double spread, WagerItemStatus expected) =>
        WagerGradingEngine.GradeItem(WagerItemType.Spread, WagerSide.Home, 30, 24, (decimal)spread)
            .Should().Be(expected);

    [Theory]
    [InlineData(WagerSide.Over, 53.5, WagerItemStatus.Won)]
    [InlineData(WagerSide.Over, 54.5, WagerItemStatus.Lost)]
    [InlineData(WagerSide.Under, 54.0, WagerItemStatus.Push)]
    public void GradeItem_Total_UsesThePointsGiven(WagerSide side, double total, WagerItemStatus expected) =>
        WagerGradingEngine.GradeItem(WagerItemType.Total, side, 30, 24, (decimal)total).Should().Be(expected);

    [Theory]
    [InlineData(WagerItemType.Spread)]
    [InlineData(WagerItemType.Total)]
    public void GradeItem_WithoutPoints_IsNoAction_NeverGradedAtZero(WagerItemType type) =>
        // At 0 the home side of 30–24 would win; without the points the leg cannot be graded fairly.
        WagerGradingEngine.GradeItem(type, type == WagerItemType.Spread ? WagerSide.Home : WagerSide.Over, 30, 24, null)
            .Should().Be(WagerItemStatus.NoAction);

    [Fact]
    public void GradeItem_MoneyLine_NeedsNoPoints() =>
        WagerGradingEngine.GradeItem(WagerItemType.MoneyLine, WagerSide.Away, 30, 24, null).Should().Be(WagerItemStatus.Lost);

    [Fact]
    public void GradeItem_TeamTotal_IsNotGradedYet() =>
        WagerGradingEngine.GradeItem(WagerItemType.TeamTotal, WagerSide.Over, 30, 24, 20m).Should().Be(WagerItemStatus.NoAction);

    // ── GradeMoneyLine ───────────────────────────────────────────────────────

    [Fact]
    public void GradeMoneyLine_HomeWins_HomeSideWon()
    {
        var result = WagerGradingEngine.GradeMoneyLine(WagerSide.Home, homeScore: 3, awayScore: 1);
        result.Should().Be(WagerItemStatus.Won);
    }

    [Fact]
    public void GradeMoneyLine_HomeWins_AwaySideLost()
    {
        var result = WagerGradingEngine.GradeMoneyLine(WagerSide.Away, homeScore: 3, awayScore: 1);
        result.Should().Be(WagerItemStatus.Lost);
    }

    [Fact]
    public void GradeMoneyLine_AwayWins_AwaySideWon()
    {
        var result = WagerGradingEngine.GradeMoneyLine(WagerSide.Away, homeScore: 1, awayScore: 2);
        result.Should().Be(WagerItemStatus.Won);
    }

    [Fact]
    public void GradeMoneyLine_Tie_ReturnsPush()
    {
        var result = WagerGradingEngine.GradeMoneyLine(WagerSide.Home, homeScore: 1, awayScore: 1);
        result.Should().Be(WagerItemStatus.Push);
    }

    // ── GradeTotal ───────────────────────────────────────────────────────────

    [Fact]
    public void GradeTotal_CombinedExceedsLine_OverWon()
    {
        var result = WagerGradingEngine.GradeTotal(WagerSide.Over, homeScore: 28, awayScore: 24, total: 47.5m);
        result.Should().Be(WagerItemStatus.Won);
    }

    [Fact]
    public void GradeTotal_CombinedBelowLine_UnderWon()
    {
        var result = WagerGradingEngine.GradeTotal(WagerSide.Under, homeScore: 17, awayScore: 14, total: 47.5m);
        result.Should().Be(WagerItemStatus.Won);
    }

    [Fact]
    public void GradeTotal_CombinedExceedsLine_UnderLost()
    {
        var result = WagerGradingEngine.GradeTotal(WagerSide.Under, homeScore: 28, awayScore: 24, total: 47.5m);
        result.Should().Be(WagerItemStatus.Lost);
    }

    [Fact]
    public void GradeTotal_CombinedExactlyOnLine_Push()
    {
        var result = WagerGradingEngine.GradeTotal(WagerSide.Over, homeScore: 24, awayScore: 24, total: 48m);
        result.Should().Be(WagerItemStatus.Push);
    }

    // ── GradeStraight ────────────────────────────────────────────────────────

    [Fact]
    public void GradeStraight_WonItem_ReturnsRiskPlusWin()
    {
        var wager = BuildStraightWager(riskAmount: 100m, winAmount: 90.91m, itemStatus: WagerItemStatus.Won);
        var (status, payout) = WagerGradingEngine.GradeStraight(wager);
        status.Should().Be(WagerStatus.Won);
        payout.Should().BeApproximately(190.91m, 0.01m);
    }

    [Fact]
    public void GradeStraight_LostItem_ReturnsZero()
    {
        var wager = BuildStraightWager(riskAmount: 100m, winAmount: 90.91m, itemStatus: WagerItemStatus.Lost);
        var (status, payout) = WagerGradingEngine.GradeStraight(wager);
        status.Should().Be(WagerStatus.Lost);
        payout.Should().Be(0m);
    }

    [Fact]
    public void GradeStraight_PushedItem_ReturnsStake()
    {
        var wager = BuildStraightWager(riskAmount: 100m, winAmount: 90.91m, itemStatus: WagerItemStatus.Push);
        var (status, payout) = WagerGradingEngine.GradeStraight(wager);
        status.Should().Be(WagerStatus.Push);
        payout.Should().Be(100m);
    }

    // ── GradeParlay ──────────────────────────────────────────────────────────

    [Fact]
    public void GradeParlay_AllLegsWon_ReturnsCompoundPayout()
    {
        // 2-team parlay, both at -110 each
        // Each decimal odds = (100/110) + 1 ≈ 1.9091
        // Product ≈ 3.6447 → payout ≈ 364.47
        var wager = BuildParlayWager(100m, new[]
        {
            (WagerItemStatus.Won, -110m),
            (WagerItemStatus.Won, -110m)
        });
        var (status, payout) = WagerGradingEngine.GradeParlay(wager);
        status.Should().Be(WagerStatus.Won);
        payout.Should().Be(364.46m, "100 + 264.46, the to-win quoted at placement");
    }

    [Fact]
    public void GradeParlay_OneLegLost_ReturnsLost()
    {
        var wager = BuildParlayWager(100m, new[]
        {
            (WagerItemStatus.Won,  -110m),
            (WagerItemStatus.Lost, -110m)
        });
        var (status, payout) = WagerGradingEngine.GradeParlay(wager);
        status.Should().Be(WagerStatus.Lost);
        payout.Should().Be(0m);
    }

    [Fact]
    public void GradeParlay_OneLegPushesOtherWins_ReducesToSingleLeg()
    {
        // Push leg excluded → parlay reduces to single leg at -110
        // Payout = 100 + 100 × (100/110) = 190.909…, rounded toward zero like a quote: 190.90
        var wager = BuildParlayWager(100m, new[]
        {
            (WagerItemStatus.Won,  -110m),
            (WagerItemStatus.Push, -110m)
        });
        var (status, payout) = WagerGradingEngine.GradeParlay(wager);
        status.Should().Be(WagerStatus.Won);
        payout.Should().Be(190.90m);
    }

    [Fact]
    public void GradeParlay_AllLegsPush_ReturnsPushWithStake()
    {
        var wager = BuildParlayWager(100m, new[]
        {
            (WagerItemStatus.Push, -110m),
            (WagerItemStatus.Push, -110m)
        });
        var (status, payout) = WagerGradingEngine.GradeParlay(wager);
        status.Should().Be(WagerStatus.Push);
        payout.Should().Be(100m);
    }

    [Fact]
    public void GradeParlay_PlusOddsLeg_ConvertsCorrectly()
    {
        // +150 leg → decimal = (150/100) + 1 = 2.5 → payout = 100 × 2.5 = 250
        var wager = BuildParlayWager(100m, new[]
        {
            (WagerItemStatus.Won, 150m)
        });
        var (status, payout) = WagerGradingEngine.GradeParlay(wager);
        status.Should().Be(WagerStatus.Won);
        payout.Should().Be(250m);
    }

    [Theory]
    [InlineData(-110, -110, -110)]
    [InlineData(-110, 150, -105)]
    [InlineData(-115, -105, 100)]
    [InlineData(120, 135, -200)]
    public void GradeParlay_AllLegsWon_PaysExactlyTheQuotedToWin(int first, int second, int third)
    {
        // Grading used to round the whole payout to even, so it could pay a cent more than the quote.
        foreach (var risk in new[] { 7.77m, 10m, 33.33m, 55m, 100m, 250.01m })
        {
            var wager = BuildParlayWager(risk,
                [(WagerItemStatus.Won, first), (WagerItemStatus.Won, second), (WagerItemStatus.Won, third)]);

            var (_, payout) = WagerGradingEngine.GradeParlay(wager);

            payout.Should().Be(risk + wager.WinAmount, $"risk {risk} at {first}/{second}/{third}");
        }
    }

    [Fact]
    public void GradeParlay_ToWinCappedAtPlacement_PaysTheCap()
    {
        // 4 × −110 quotes 1228.33 to win on 100; the customer's max parlay payout capped it at 500.
        var legs = Enumerable.Repeat((WagerItemStatus.Won, -110m), 4).ToArray();
        var wager = BuildParlayWager(100m, legs, winAmount: 500m);

        var (status, payout) = WagerGradingEngine.GradeParlay(wager);

        status.Should().Be(WagerStatus.Won);
        payout.Should().Be(600m, "stake 100 + the capped to-win 500");
    }

    [Fact]
    public void GradeParlay_CappedParlayWithPushedLegs_PaysTheLowerOfReducedOddsAndCap()
    {
        // Capped at 500 to win; two legs push, so the parlay is a 2-teamer paying 264.46 to win.
        var wager = BuildParlayWager(100m,
        [
            (WagerItemStatus.Won, -110m), (WagerItemStatus.Won, -110m),
            (WagerItemStatus.Push, -110m), (WagerItemStatus.Push, -110m)
        ], winAmount: 500m);

        var (_, payout) = WagerGradingEngine.GradeParlay(wager);

        payout.Should().Be(364.46m);
    }

    [Fact]
    public void GradeParlay_NoActionLeg_DropsOutLikeAPush()
    {
        var wager = BuildParlayWager(100m, [(WagerItemStatus.Won, 150m), (WagerItemStatus.NoAction, -110m)]);

        var (status, payout) = WagerGradingEngine.GradeParlay(wager);

        status.Should().Be(WagerStatus.Won);
        payout.Should().Be(250m);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private static Wager BuildStraightWager(decimal riskAmount, decimal winAmount, WagerItemStatus itemStatus)
        => new()
        {
            WagerType  = WagerType.Straight,
            RiskAmount = riskAmount,
            WinAmount  = winAmount,
            Items = new List<WagerItem>
            {
                new()
                {
                    Status            = itemStatus,
                    LineAtTimeOfWager = -110m,
                    ItemType          = WagerItemType.Spread,
                    Side              = WagerSide.Home
                }
            }
        };

    /// <summary>A parlay whose to-win is the one quoted at placement, or <paramref name="winAmount"/> (a capped quote).</summary>
    private static Wager BuildParlayWager(decimal riskAmount, (WagerItemStatus Status, decimal Line)[] legs, decimal? winAmount = null)
        => new()
        {
            WagerType  = WagerType.Parlay,
            RiskAmount = riskAmount,
            WinAmount  = winAmount
                ?? WagerPricing.CalculateWinAmount(WagerType.Parlay, riskAmount, legs.Select(l => l.Line).ToList()),
            Items      = legs.Select((l, _) => new WagerItem
            {
                Status            = l.Status,
                LineAtTimeOfWager = l.Line,
                ItemType          = WagerItemType.Spread,
                Side              = WagerSide.Home
            }).ToList()
        };
}
