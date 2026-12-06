using FluentValidation;

namespace BettingService.Models.Requests;

public class SetSpreadRequest
{
    public decimal Spread { get; set; }
    public decimal Juice { get; set; } = -110;
}

public class SetMoneyLineRequest
{
    public decimal HomeMoneyLine { get; set; }
    public decimal AwayMoneyLine { get; set; }
}

public class SetTotalRequest
{
    public decimal Total { get; set; }
    public decimal OverJuice { get; set; } = -110;
    public decimal UnderJuice { get; set; } = -110;
}

/// <summary>
/// An agent's shade on one period's lines, applied to that agent's customers when they wager
/// (<see cref="Services.WagerPricing.ForAgent"/>).
/// </summary>
public class ApplyShadeRequest
{
    public int AgentId { get; set; }

    /// <summary>Points added to the home team's spread, in half points (−0.5 makes the home side harder).</summary>
    public decimal? SpreadAdjustment { get; set; }

    /// <summary>Cents added to the home moneyline across the ±100 gap (+10 pays more: −110 → −100).</summary>
    public decimal? HomeMoneyLineAdjustment { get; set; }

    /// <summary>Cents added to the away moneyline across the ±100 gap.</summary>
    public decimal? AwayMoneyLineAdjustment { get; set; }

    /// <summary>Points added to the total, in half points.</summary>
    public decimal? TotalAdjustment { get; set; }
}

public class ApplyShadeRequestValidator : AbstractValidator<ApplyShadeRequest>
{
    /// <summary>Largest shade accepted: a guard against typos, far beyond any real shade.</summary>
    public const decimal MaxPoints = 10m, MaxCents = 100m;

    public ApplyShadeRequestValidator()
    {
        RuleFor(x => x.AgentId).GreaterThan(0);
        RuleFor(x => x.SpreadAdjustment).Must(BeHalfPoints).When(x => x.SpreadAdjustment.HasValue)
            .WithMessage($"The spread shade must be in half points, at most {MaxPoints}.");
        RuleFor(x => x.TotalAdjustment).Must(BeHalfPoints).When(x => x.TotalAdjustment.HasValue)
            .WithMessage($"The total shade must be in half points, at most {MaxPoints}.");
        RuleFor(x => x.HomeMoneyLineAdjustment).Must(BeWholeCents).When(x => x.HomeMoneyLineAdjustment.HasValue)
            .WithMessage($"The home moneyline shade must be whole cents, at most {MaxCents}.");
        RuleFor(x => x.AwayMoneyLineAdjustment).Must(BeWholeCents).When(x => x.AwayMoneyLineAdjustment.HasValue)
            .WithMessage($"The away moneyline shade must be whole cents, at most {MaxCents}.");
    }

    private static bool BeHalfPoints(decimal? value) =>
        value is { } v && Math.Abs(v) <= MaxPoints && v * 2 == decimal.Truncate(v * 2);

    private static bool BeWholeCents(decimal? value) =>
        value is { } v && Math.Abs(v) <= MaxCents && v == decimal.Truncate(v);
}
