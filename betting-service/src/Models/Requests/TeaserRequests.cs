using BettingService.Entities;
using FluentValidation;

namespace BettingService.Models.Requests;

/// <summary>A new teaser: its tie rule, how many legs it takes, the points per sport, and its pay card.</summary>
public class CreateTeaserRequest
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public TeaserTieRule Ties { get; set; }
    public int MinPicks { get; set; }
    public int MaxPicks { get; set; }

    /// <summary>Offered to customers without a teaser list of their own (default true).</summary>
    public bool IsBaseOffering { get; set; } = true;
    public List<TeaserSportRuleRequest> SportRules { get; set; } = [];
    public List<TeaserPayCardEntryRequest> PayCard { get; set; } = [];
}

public class TeaserSportRuleRequest
{
    public int SportTypeId { get; set; }
    public WagerItemType ItemType { get; set; }
    public decimal Points { get; set; }
}

public class TeaserPayCardEntryRequest
{
    public int LegsPicked { get; set; }
    public int LegsWon { get; set; }

    /// <summary>American odds.</summary>
    public decimal Price { get; set; }
}

public class SetTeaserSuspendedRequest
{
    public bool Suspended { get; set; }
}

public class SetTeaserBaseOfferingRequest
{
    public bool BaseOffering { get; set; }
}

/// <summary>The teasers one customer is offered instead of the base offering. An empty list offers none.</summary>
public class SetCustomerTeasersRequest
{
    public List<int> TeaserIds { get; set; } = [];
}

public class SetCustomerTeasersRequestValidator : AbstractValidator<SetCustomerTeasersRequest>
{
    /// <summary>More than any book offers; it bounds the request.</summary>
    public const int MaxTeasers = 200;

    public SetCustomerTeasersRequestValidator()
    {
        RuleFor(x => x.TeaserIds).Cascade(CascadeMode.Stop).NotNull()
            .Must(ids => ids.Count <= MaxTeasers).WithMessage($"A customer can be offered at most {MaxTeasers} teasers.")
            .Must(ids => ids.Distinct().Count() == ids.Count).WithMessage("A teaser is listed more than once.");
        RuleForEach(x => x.TeaserIds).GreaterThan(0);
    }
}

public class CreateTeaserRequestValidator : AbstractValidator<CreateTeaserRequest>
{
    public CreateTeaserRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(50);
        RuleFor(x => x.Description).MaximumLength(255);
        RuleFor(x => x.Ties).IsInEnum();
        RuleFor(x => x.MinPicks).InclusiveBetween(2, CreateWagerRequestValidator.MaxTeaserLegs);
        RuleFor(x => x.MaxPicks).InclusiveBetween(2, CreateWagerRequestValidator.MaxTeaserLegs)
            .GreaterThanOrEqualTo(x => x.MinPicks);

        RuleFor(x => x.SportRules).NotEmpty().WithMessage("A teaser must tease at least one sport and market.");
        RuleForEach(x => x.SportRules).ChildRules(rule =>
        {
            rule.RuleFor(r => r.SportTypeId).GreaterThan(0);
            rule.RuleFor(r => r.ItemType).Must(t => t is WagerItemType.Spread or WagerItemType.Total)
                .WithMessage("Only spread and total legs can be teased.");
            rule.RuleFor(r => r.Points).GreaterThan(0).LessThanOrEqualTo(20)
                .Must(p => p * 2 == decimal.Truncate(p * 2)).WithMessage("Teaser points move in half points.");
        });
        RuleFor(x => x.SportRules)
            .Must(rules => rules.Select(r => (r.SportTypeId, r.ItemType)).Distinct().Count() == rules.Count)
            .WithMessage("Each sport and market can be teased only once.");

        RuleForEach(x => x.PayCard).ChildRules(entry =>
        {
            entry.RuleFor(e => e.LegsWon).GreaterThan(0).LessThanOrEqualTo(e => e.LegsPicked);
            entry.RuleFor(e => e.Price).Must(p => p <= -100 || p >= 100)
                .WithMessage("A pay card price is American odds: −100 or below, or +100 or above.");
        });
        RuleFor(x => x.PayCard)
            .Must(card => card.Select(e => (e.LegsPicked, e.LegsWon)).Distinct().Count() == card.Count)
            .WithMessage("The pay card has more than one price for the same legs picked and won.");
        RuleFor(x => x)
            .Must(x => x.PayCard.All(e => e.LegsPicked >= x.MinPicks && e.LegsPicked <= x.MaxPicks))
            .WithMessage("Every pay card entry must be for a number of legs the teaser takes.")
            .Must(x => Enumerable.Range(x.MinPicks, Math.Max(0, x.MaxPicks - x.MinPicks + 1))
                .All(picked => x.PayCard.Any(e => e.LegsPicked == picked && e.LegsWon == picked)))
            .WithMessage("The pay card must price every number of legs the teaser takes when all of them win.");
    }
}
