using Cog.Domain.Common;
using FluentAssertions;

namespace Cog.Domain.Tests;

public class ResultTests
{
    [Fact]
    public void Success_CarriesTheValue_AndNoError()
    {
        var result = Result<int>.Success(42);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(42);
        result.Error.Should().BeNull();
        result.ErrorCode.Should().BeNull();
    }

    [Fact]
    public void Success_MayCarryANullValue()
    {
        var result = Result<string?>.Success(null);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().BeNull();
    }

    [Theory]
    [InlineData("CODE")]
    [InlineData(null)]
    public void Failure_CarriesTheErrorAndCode_AndNoValue(string? code)
    {
        var result = Result<int>.Failure("went wrong", code);

        result.IsSuccess.Should().BeFalse();
        result.Value.Should().Be(default);
        result.Error.Should().Be("went wrong");
        result.ErrorCode.Should().Be(code);
    }

    [Fact]
    public void Failure_WithoutACode_HasANullCode() =>
        Result<int>.Failure("went wrong").ErrorCode.Should().BeNull();

    [Fact]
    public void ResultWithoutValue_SuccessAndFailure()
    {
        var ok = Result.Success();
        var failed = Result.Failure("refused", "NOPE");

        (ok.IsSuccess, ok.Error, ok.ErrorCode).Should().Be((true, null, null));
        (failed.IsSuccess, failed.Error, failed.ErrorCode).Should().Be((false, "refused", "NOPE"));
        Result.Failure("refused").ErrorCode.Should().BeNull();
    }
}
