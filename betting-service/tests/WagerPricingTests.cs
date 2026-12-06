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

    [Theory]
    [InlineData(WagerType.Teaser)]
    [InlineData(WagerType.IfBet)]
    [InlineData(WagerType.Reverse)]
    [InlineData(WagerType.ActionReverse)]
    public void UnsupportedTypes_Throw(WagerType type) =>
        FluentActions.Invoking(() => WagerPricing.CalculateWinAmount(type, 100m, [-110m]))
            .Should().Throw<NotSupportedException>();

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
