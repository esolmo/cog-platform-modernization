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
}
