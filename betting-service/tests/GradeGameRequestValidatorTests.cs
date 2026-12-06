using BettingService.Models.Requests;
using FluentAssertions;

namespace BettingService.Tests;

public class GradeGameRequestValidatorTests
{
    private readonly GradeGameRequestValidator _validator = new();

    private bool IsValid(PeriodScoreRequest score) =>
        _validator.Validate(new GradeGameRequest { PeriodScores = [score] }).IsValid;

    [Theory]
    [InlineData(30, 20)]
    [InlineData(0, 0)]
    public void Score_BothNonNegative_IsValid(int home, int away) =>
        IsValid(new PeriodScoreRequest { PeriodId = 1, HomeScore = home, AwayScore = away }).Should().BeTrue();

    [Fact]
    public void NoAction_WithoutScores_IsValid() =>
        IsValid(new PeriodScoreRequest { PeriodId = 1, NoAction = true }).Should().BeTrue();

    [Theory]
    [InlineData(null, 20, false)]
    [InlineData(30, null, false)]
    [InlineData(null, null, false)]
    [InlineData(-1, 20, false)]
    [InlineData(30, -1, false)]
    [InlineData(30, 20, true)]
    [InlineData(null, 0, true)]
    public void UnusableScore_IsInvalid(int? home, int? away, bool noAction) =>
        IsValid(new PeriodScoreRequest { PeriodId = 1, HomeScore = home, AwayScore = away, NoAction = noAction })
            .Should().BeFalse();

    [Fact]
    public void Error_NamesThePeriod()
    {
        var result = _validator.Validate(new GradeGameRequest
        {
            PeriodScores = [new PeriodScoreRequest { PeriodId = 7, HomeScore = -2, AwayScore = 1 }]
        });

        result.Errors.Should().ContainSingle().Which.ErrorMessage.Should().Be("Period 7: scores cannot be negative.");
    }

    [Fact]
    public void PeriodId_MustBePositive() =>
        IsValid(new PeriodScoreRequest { PeriodId = 0, HomeScore = 1, AwayScore = 1 }).Should().BeFalse();
}
