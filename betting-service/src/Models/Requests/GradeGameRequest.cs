using FluentValidation;

namespace BettingService.Models.Requests;

public class GradeGameRequest
{
    public List<PeriodScoreRequest> PeriodScores { get; set; } = [];
}

/// <summary>
/// The final score of one period, or <see cref="NoAction"/> for a period that was not played
/// (an abandoned half, a rained-out inning): its legs are graded no action and their stakes released.
/// </summary>
public class PeriodScoreRequest
{
    public int PeriodId { get; set; }

    /// <summary>Required unless <see cref="NoAction"/>; never negative.</summary>
    public int? HomeScore { get; set; }

    /// <summary>Required unless <see cref="NoAction"/>; never negative.</summary>
    public int? AwayScore { get; set; }

    public bool NoAction { get; set; }

    /// <summary>Why the request is not a usable score, or null when it is.</summary>
    internal string? Problem => NoAction
        ? HomeScore is not null || AwayScore is not null ? "a no-action period takes no score" : null
        : HomeScore is null || AwayScore is null ? "both scores are required"
        : HomeScore < 0 || AwayScore < 0 ? "scores cannot be negative"
        : null;
}

public class GradeGameRequestValidator : AbstractValidator<GradeGameRequest>
{
    public GradeGameRequestValidator()
    {
        RuleForEach(x => x.PeriodScores).ChildRules(score =>
        {
            score.RuleFor(s => s.PeriodId).GreaterThan(0);
            score.RuleFor(s => s.Problem).Null()
                .WithName("Score")
                .WithMessage((s, problem) => $"Period {s.PeriodId}: {problem}.");
        });
    }
}
