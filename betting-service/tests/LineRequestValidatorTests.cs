using BettingService.Models.Requests;
using FluentAssertions;
using Xunit;

namespace BettingService.Tests;

public class LineRequestValidatorTests
{
    [Theory]
    [InlineData(-110)]
    [InlineData(-100)]
    [InlineData(100)]
    [InlineData(250)]
    [InlineData(-100000)]
    public void AmericanPrices_AreAccepted(decimal price) => LineRules.IsAmericanPrice(price).Should().BeTrue();

    [Theory]
    [InlineData(0)]       // pays nothing on a win
    [InlineData(-50)]     // between -100 and +100: no such price
    [InlineData(99)]
    [InlineData(100001)]
    public void ImpossiblePrices_AreRefused(decimal price) => LineRules.IsAmericanPrice(price).Should().BeFalse();

    [Fact]
    public void Spread_HalfPoints_PickEmAllowed()
    {
        var validator = new SetSpreadRequestValidator();

        validator.Validate(new SetSpreadRequest { Spread = -3.5m }).IsValid.Should().BeTrue();
        validator.Validate(new SetSpreadRequest { Spread = 0m }).IsValid.Should().BeTrue();
        validator.Validate(new SetSpreadRequest { Spread = -3.25m }).IsValid.Should().BeFalse();
        validator.Validate(new SetSpreadRequest { Spread = 150m }).IsValid.Should().BeFalse();
        validator.Validate(new SetSpreadRequest { Spread = -3m, Juice = 0m }).IsValid.Should().BeFalse();
    }

    [Fact]
    public void MoneyLine_EmptyBody_IsRefused()
    {
        var validator = new SetMoneyLineRequestValidator();

        validator.Validate(new SetMoneyLineRequest()).Errors.Should().HaveCount(2);
        validator.Validate(new SetMoneyLineRequest { HomeMoneyLine = -125m, AwayMoneyLine = 105m }).IsValid.Should().BeTrue();
    }

    [Fact]
    public void Total_MustBePositiveHalfPoints()
    {
        var validator = new SetTotalRequestValidator();

        validator.Validate(new SetTotalRequest { Total = 221m }).IsValid.Should().BeTrue();
        validator.Validate(new SetTotalRequest { Total = 44.5m }).IsValid.Should().BeTrue();
        validator.Validate(new SetTotalRequest { Total = 0m }).IsValid.Should().BeFalse();
        validator.Validate(new SetTotalRequest { Total = 44.3m }).IsValid.Should().BeFalse();
        validator.Validate(new SetTotalRequest { Total = 44.5m, UnderJuice = 50m }).IsValid.Should().BeFalse();
    }
}
