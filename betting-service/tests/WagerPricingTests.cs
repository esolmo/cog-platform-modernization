using BettingService.Services;
using BettingService.Entities;
using FluentAssertions;

namespace BettingService.Tests;

public class WagerPricingTests
{
    private static LineSet FullLines() => new()
    {
        Spread = -3.5m, SpreadJuice = -110m,
        HomeMoneyLine = -150m, AwayMoneyLine = 130m,
        Total = 47.5m, OverJuice = -105m, UnderJuice = -115m,
        OfferingSpread = true, OfferingMoneyLine = true, OfferingTotal = true
    };

    [Theory]
    [InlineData(WagerItemType.Spread,    WagerSide.Away,  -110)]
    [InlineData(WagerItemType.MoneyLine, WagerSide.Home,  -150)]
    [InlineData(WagerItemType.MoneyLine, WagerSide.Away,   130)]
    [InlineData(WagerItemType.Total,     WagerSide.Over,  -105)]
    [InlineData(WagerItemType.Total,     WagerSide.Under, -115)]
    public void GetLine_OfferedMarket_ReturnsPostedPrice(WagerItemType type, WagerSide side, int expected)
    {
        var (line, error) = WagerPricing.GetLine(FullLines(), type, side);

        error.Should().BeNull();
        line.Should().Be(expected);
    }

    [Fact]
    public void GetLine_MarketNotOffered_IsError()
    {
        var lines = FullLines();
        lines.OfferingTotal = false;

        WagerPricing.GetLine(lines, WagerItemType.Total, WagerSide.Over).Error.Should().NotBeNull();
    }

    [Fact]
    public void GetLine_MissingPrice_IsError_NotADefault()
    {
        var lines = FullLines();
        lines.HomeMoneyLine = null;
        lines.SpreadJuice = null;

        WagerPricing.GetLine(lines, WagerItemType.MoneyLine, WagerSide.Home).Error.Should().NotBeNull();
        WagerPricing.GetLine(lines, WagerItemType.Spread, WagerSide.Home).Error.Should().NotBeNull();
    }

    [Fact]
    public void GetLine_ForATeaserLeg_DoesNotNeedAPrice_ButStillNeedsTheMarket()
    {
        var lines = FullLines();
        lines.SpreadJuice = null;
        lines.OverJuice = 50m;   // not American odds: treated as no price

        WagerPricing.GetLine(lines, WagerItemType.Spread, WagerSide.Home, requirePrice: false).Should().Be(((decimal?)null, (string?)null));
        WagerPricing.GetLine(lines, WagerItemType.Total, WagerSide.Over, requirePrice: false).Should().Be(((decimal?)null, (string?)null));
        WagerPricing.GetLine(lines, WagerItemType.Total, WagerSide.Under, requirePrice: false).Line.Should().Be(-115m, "a posted price is still recorded");

        lines.OfferingSpread = false;
        WagerPricing.GetLine(lines, WagerItemType.Spread, WagerSide.Home, requirePrice: false).Error.Should().NotBeNull();
        WagerPricing.GetLine(lines, WagerItemType.Total, WagerSide.Home, requirePrice: false).Error.Should().NotBeNull("the side must fit the market");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(50)]
    [InlineData(-99)]
    public void GetLine_InvalidAmericanOdds_IsError(int price)
    {
        var lines = FullLines();
        lines.HomeMoneyLine = price;

        WagerPricing.GetLine(lines, WagerItemType.MoneyLine, WagerSide.Home).Error.Should().NotBeNull();
    }

    [Theory]
    [InlineData(WagerItemType.Spread, WagerSide.Over)]
    [InlineData(WagerItemType.Total, WagerSide.Home)]
    public void GetLine_SideNotValidForMarket_IsError(WagerItemType type, WagerSide side) =>
        WagerPricing.GetLine(FullLines(), type, side).Error.Should().NotBeNull();

    [Theory]
    [InlineData(110, -110, 100)]
    [InlineData(150, -150, 100)]
    [InlineData(100,  130, 130)]
    [InlineData(100,  100, 100)]
    public void Straight_WinAmount(decimal risk, decimal line, decimal expectedWin) =>
        WagerPricing.CalculateWinAmount(WagerType.Straight, risk, [line]).Should().Be(expectedWin);

    [Fact]
    public void Parlay_TwoLegsAtMinus110_PaysAbout2Point64ToOne()
    {
        // 1.9091 × 1.9091 = 3.6446 → win 264.46 on 100 (the old formula returned 364.4 incl. stake).
        WagerPricing.CalculateWinAmount(WagerType.Parlay, 100m, [-110m, -110m]).Should().Be(264.46m);
    }

    [Fact]
    public void Parlay_UsesEachLegsOwnPrice()
    {
        WagerPricing.CalculateWinAmount(WagerType.Parlay, 100m, [130m, 150m]).Should().Be(475m);
    }

    [Fact]
    public void AnUndefinedType_Throws() =>
        FluentActions.Invoking(() => WagerPricing.CalculateWinAmount((WagerType)99, 100m, [-110m]))
            .Should().Throw<NotSupportedException>();

    // ── Reverses ─────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(2, 2)]
    [InlineData(3, 6)]
    [InlineData(6, 30)]
    public void Reverse_IsEveryOrderedPairOfIfBets(int legs, int ifBets) =>
        WagerPricing.ReverseIfBetCount(legs).Should().Be(ifBets);

    [Fact]
    public void Reverse_WinsWhatEveryIfBetPaysWhenAllLegsWin()
    {
        // 110 at +130 wins 143; 110 at −110 wins 100. Two legs: A→B and B→A each win 243.
        WagerPricing.CalculateReverseWinAmount(110m, [130m, -110m]).Should().Be(486m);
        // Three legs: six if-bets, each leg in four of them: 4 × (143 + 100 + 100).
        WagerPricing.CalculateReverseWinAmount(110m, [130m, -110m, -110m]).Should().Be(1372m);
    }

    [Theory]
    [InlineData(WagerType.Reverse)]
    [InlineData(WagerType.ActionReverse)]
    public void Reverse_IsNotPricedAsOneChain(WagerType type) =>
        FluentActions.Invoking(() => WagerPricing.CalculateWinAmount(type, 100m, [-110m, -110m]))
            .Should().Throw<ArgumentException>();

    [Fact]
    public void Reverse_NeedsTwoLegs() =>
        FluentActions.Invoking(() => WagerPricing.CalculateReverseWinAmount(100m, [-110m]))
            .Should().Throw<ArgumentException>();

    // ── If-bets and teasers ──────────────────────────────────────────────────

    [Fact]
    public void IfBet_WinsTheSumOfItsLegsStraightWins()
    {
        // 110 at +130 wins 143; 110 at −110 wins 100.
        WagerPricing.CalculateWinAmount(WagerType.IfBet, 110m, [130m, -110m]).Should().Be(243m);
    }

    [Fact]
    public void IfBet_RoundsEachLegTowardZero()
    {
        // 100 at −110 wins 90.909… → 90.90 per leg, not 181.81 rounded once.
        WagerPricing.CalculateWinAmount(WagerType.IfBet, 100m, [-110m, -110m]).Should().Be(181.80m);
    }

    [Fact]
    public void Teaser_IsNotPricedFromItsLegs() =>
        FluentActions.Invoking(() => WagerPricing.CalculateWinAmount(WagerType.Teaser, 100m, [-110m, -110m]))
            .Should().Throw<ArgumentException>().WithMessage("*pay card*");

    [Theory]
    [InlineData(110,  -110, 100)]
    [InlineData(100,   160, 160)]
    [InlineData(100,  -120, 83.33)]
    public void Teaser_PaysItsPayCardPrice(double risk, int price, double expectedWin) =>
        WagerPricing.CalculateTeaserWinAmount((decimal)risk, price).Should().Be((decimal)expectedWin);

    [Fact]
    public void Teaser_PayCardPriceMustBeAmericanOdds() =>
        FluentActions.Invoking(() => WagerPricing.CalculateTeaserWinAmount(100m, 50m))
            .Should().Throw<ArgumentOutOfRangeException>();

    [Theory]
    [InlineData(-7,   WagerSide.Home,  6, -1)]     // home −7 → −1
    [InlineData(-7,   WagerSide.Away,  6, -13)]    // away +7 → +13 (home −13)
    [InlineData(3.5,  WagerSide.Home,  6, 9.5)]    // home dog +3.5 → +9.5
    [InlineData(47.5, WagerSide.Over,  6, 41.5)]
    [InlineData(47.5, WagerSide.Under, 6, 53.5)]
    public void TeasePoints_MovesTheLineInTheBettorsFavour(double points, WagerSide side, double teaser, double expected) =>
        WagerPricing.TeasePoints((decimal)points, side, (decimal)teaser).Should().Be((decimal)expected);

    [Fact]
    public void TeasedLegs_GradeAsTheBettorExpects()
    {
        // Home −7 teased 6 → −1: a 3-point home win covers; the untouched −7 would lose.
        var homeLeg = WagerPricing.TeasePoints(-7m, WagerSide.Home, 6m);
        WagerGradingEngine.GradeSpread(WagerSide.Home, 20, 17, homeLeg).Should().Be(WagerItemStatus.Won);

        // Away +7 teased 6 → +13: a 10-point home win still covers for the away side.
        var awayLeg = WagerPricing.TeasePoints(-7m, WagerSide.Away, 6m);
        WagerGradingEngine.GradeSpread(WagerSide.Away, 27, 17, awayLeg).Should().Be(WagerItemStatus.Won);
    }

    // ── Agent shades ─────────────────────────────────────────────────────────

    [Theory]
    [InlineData(-110,   5, -105)]
    [InlineData(-105,  10,  105)]
    [InlineData( 105, -10, -105)]
    [InlineData(-110, -10, -120)]
    [InlineData( 150,  10,  160)]
    [InlineData(-100,   0, -100)]
    [InlineData(-110,  10,  100)]   // even money
    [InlineData( 100, -10, -110)]
    public void ShiftAmericanOdds_CountsCentsAcrossTheGap(int line, int cents, int expected) =>
        WagerPricing.ShiftAmericanOdds(line, cents).Should().Be(expected);

    [Fact]
    public void ShiftAmericanOdds_NoPriceOrNoShade_IsUnchanged()
    {
        WagerPricing.ShiftAmericanOdds(null, 10m).Should().BeNull();
        WagerPricing.ShiftAmericanOdds(-110m, null).Should().Be(-110m);
    }

    [Fact]
    public void ForAgent_AppliesOnlyThatAgentsShade()
    {
        var lines = FullLines();
        lines.Shades.Add(new LineShade
        {
            AgentId = 7, SpreadAdjustment = -0.5m, TotalAdjustment = 1m,
            HomeMoneyLineAdjustment = -10m, AwayMoneyLineAdjustment = 5m
        });
        lines.Shades.Add(new LineShade { AgentId = 8, SpreadAdjustment = 3m });

        var offered = WagerPricing.ForAgent(lines, 7);

        offered.Spread.Should().Be(-4m);
        offered.Total.Should().Be(48.5m);
        offered.HomeMoneyLine.Should().Be(-160m);
        offered.AwayMoneyLine.Should().Be(135m);
        offered.SpreadJuice.Should().Be(-110m, "juice is not shaded");
        offered.OverJuice.Should().Be(-105m);
        offered.OfferingSpread.Should().BeTrue();
        lines.Spread.Should().Be(-3.5m, "the posted line set is not changed");
    }

    [Fact]
    public void ForAgent_TheNearestShadeInTheChain_AppliesWhole()
    {
        var lines = FullLines();
        lines.Shades.Add(new LineShade { AgentId = 1, SpreadAdjustment = -1m, TotalAdjustment = 2m });   // master
        lines.Shades.Add(new LineShade { AgentId = 2, SpreadAdjustment = 0.5m });                        // agent

        // Sub-agent 3 has no shade: its agent's applies, whole (the master's total is not added).
        var offered = WagerPricing.ForAgent(lines, [3, 2, 1]);
        offered.Spread.Should().Be(-3m);
        offered.Total.Should().Be(47.5m);

        // Without the agent's, the master's.
        WagerPricing.ForAgent(lines, [4, 1]).Total.Should().Be(49.5m);
        // Agent 9's chain has no shade.
        WagerPricing.ForAgent(lines, [9]).Spread.Should().Be(-3.5m);
    }

    [Fact]
    public void ForAgent_WithoutAShade_OffersThePostedLines()
    {
        var lines = FullLines();
        lines.Shades.Add(new LineShade { AgentId = 8, SpreadAdjustment = 3m, HomeMoneyLineAdjustment = 20m });

        var offered = WagerPricing.ForAgent(lines, 7);

        offered.Should().BeEquivalentTo(lines, o => o.Excluding(l => l.Shades).Excluding(l => l.GamePeriod));
    }

    [Fact]
    public void ForAgent_PartialShade_LeavesTheOtherMarketsAlone()
    {
        var lines = FullLines();
        lines.Shades.Add(new LineShade { AgentId = 7, TotalAdjustment = -0.5m });

        var offered = WagerPricing.ForAgent(lines, 7);

        offered.Total.Should().Be(47m);
        offered.Spread.Should().Be(-3.5m);
        offered.HomeMoneyLine.Should().Be(-150m);
    }
}
