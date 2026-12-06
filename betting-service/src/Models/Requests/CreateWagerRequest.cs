using BettingService.Entities;
using FluentValidation;

namespace BettingService.Models.Requests;

public class CreateWagerRequest
{
    public int CustomerId { get; set; }
    public WagerType WagerType { get; set; }

    /// <summary>
    /// The stake. A straight, parlay or teaser risks it once; every leg of an if-bet risks it, and
    /// it is also the most the if-bet can lose, so it is what placement holds.
    /// </summary>
    public decimal RiskAmount { get; set; }
    public string? IdempotencyKey { get; set; }

    /// <summary>Teasers only: the teaser placed (<c>GET /api/teasers</c>).</summary>
    public int? TeaserId { get; set; }

    /// <summary>If-bets only: whether a pushed or no-action leg still plays the next leg.</summary>
    public bool ContinueOnPush { get; set; }

    /// <summary>The legs; an if-bet plays them in this order.</summary>
    public List<WagerItemRequest> Items { get; set; } = [];
}

public class WagerItemRequest
{
    public int GamePeriodId { get; set; }
    public WagerItemType ItemType { get; set; }
    public WagerSide Side { get; set; }
}

public class CreateWagerRequestValidator : AbstractValidator<CreateWagerRequest>
{
    public const int MaxParlayLegs = 15;
    public const int MaxTeaserLegs = 15;

    /// <summary>No if-bet leg limit was found in the legacy system; eight keeps a chain readable.</summary>
    public const int MaxIfBetLegs = 8;

    /// <summary>
    /// A reverse of n legs is n·(n−1) if-bets: six legs are 30. Legacy offered reverses by chart
    /// (<c>CustActionReverse</c>), rarely past a few teams.
    /// </summary>
    public const int MaxReverseLegs = 6;

    public CreateWagerRequestValidator()
    {
        RuleFor(x => x.CustomerId).GreaterThan(0);
        RuleFor(x => x.RiskAmount).GreaterThan(0).LessThanOrEqualTo(100_000);
        RuleFor(x => x.Items).NotEmpty().WithMessage("A wager must have at least one item.");
        RuleForEach(x => x.Items).ChildRules(item =>
        {
            item.RuleFor(i => i.GamePeriodId).GreaterThan(0);
        });

        When(x => x.WagerType == WagerType.Straight, () =>
            RuleFor(x => x.Items).Must(i => i.Count == 1)
                .WithMessage("Straight wager must have exactly one item."));

        When(x => x.WagerType == WagerType.Parlay, () =>
            RuleFor(x => x.Items).Must(i => i.Count is >= 2 and <= MaxParlayLegs)
                .WithMessage($"Parlay wager must have 2–{MaxParlayLegs} items."));

        When(x => x.WagerType == WagerType.Teaser, () =>
        {
            RuleFor(x => x.TeaserId).NotNull().GreaterThan(0)
                .WithMessage("A teaser must name the teaser placed (teaserId).");
            RuleFor(x => x.Items).Must(i => i.Count is >= 2 and <= MaxTeaserLegs)
                .WithMessage($"Teaser wager must have 2–{MaxTeaserLegs} items.");
            RuleForEach(x => x.Items).Must(i => i.ItemType is WagerItemType.Spread or WagerItemType.Total)
                .WithMessage("Only spread and total legs can be teased.");
        }).Otherwise(() =>
            RuleFor(x => x.TeaserId).Null().WithMessage("Only a teaser takes a teaserId."));

        When(x => x.WagerType == WagerType.IfBet, () =>
            RuleFor(x => x.Items).Must(i => i.Count is >= 2 and <= MaxIfBetLegs)
                .WithMessage($"If-bet wager must have 2–{MaxIfBetLegs} items."));

        When(x => x.WagerType is WagerType.Reverse or WagerType.ActionReverse, () =>
            RuleFor(x => x.Items).Must(i => i.Count is >= 2 and <= MaxReverseLegs)
                .WithMessage($"A reverse must have 2–{MaxReverseLegs} items."));

        // An action reverse always continues on a push or no action; a win reverse and an if-bet choose.
        When(x => x.WagerType is not (WagerType.IfBet or WagerType.Reverse), () =>
            RuleFor(x => x.ContinueOnPush).Equal(false)
                .WithMessage("Only an if-bet or a reverse takes continueOnPush (an action reverse always continues)."));
    }
}
