using CasinoService.Models.Requests;
using FluentAssertions;
using Xunit;

namespace CasinoService.Tests.Unit;

public class RequestValidatorTests
{
    [Theory]
    [InlineData("0.01", true)]
    [InlineData("1234567890123456.99", true)]
    [InlineData("0", false)]
    [InlineData("-5", false)]
    [InlineData("10.005", false)]
    [InlineData("12345678901234567.00", false)]
    public void TransferAmount_MustBePositive_WithAtMostTwoDecimals(string amount, bool valid) =>
        new TransferFundsRequestValidator().Validate(new TransferFundsRequest(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)))
            .IsValid.Should().Be(valid);

    [Theory]
    [InlineData("Tom", true)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    public void Nickname_IsRequired(string nickname, bool valid) =>
        new RegisterPlayerRequestValidator().Validate(new RegisterPlayerRequest(nickname, ""))
            .IsValid.Should().Be(valid);

    [Theory]
    [InlineData(50, true)]
    [InlineData(51, false)]
    public void Nickname_IsAtMost50Characters(int length, bool valid) =>
        new RegisterPlayerRequestValidator().Validate(new RegisterPlayerRequest(new string('n', length), ""))
            .IsValid.Should().Be(valid);
}
