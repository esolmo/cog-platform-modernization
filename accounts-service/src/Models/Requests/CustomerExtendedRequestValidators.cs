using AccountsService.Entities;
using FluentValidation;

namespace AccountsService.Models.Requests;

// Validators for the requests in CustomerExtendedRequests.cs. Without them a negative free-play
// award took free play away, negative limits were stored, and text longer than its column
// failed in SQL Server as a 500 instead of a 400.

internal static class MoneyRules
{
    /// <summary>A stored money value: no more than 2 decimal places (columns are decimal(18,2)).</summary>
    public static bool HasCents(decimal value) => decimal.Round(value, 2) == value;

    public static bool HasCents(decimal? value) => value is null || HasCents(value.Value);

    /// <summary>The largest limit accepted: far above any real limit, well inside decimal(18,2).</summary>
    public const decimal MaxLimit = TransactionLimits.MaxAmount * 1_000;
}

public class UpdateCustomerWagerLimitsRequestValidator : AbstractValidator<UpdateCustomerWagerLimitsRequest>
{
    public UpdateCustomerWagerLimitsRequestValidator()
    {
        foreach (var limit in new System.Linq.Expressions.Expression<Func<UpdateCustomerWagerLimitsRequest, decimal?>>[]
                 {
                     x => x.MaxStraightWager, x => x.MaxParlayWager, x => x.MaxParlayPayout, x => x.MaxTeaserWager,
                     x => x.MaxIfBetWager, x => x.MaxLotteryPick3, x => x.MaxLotteryPick4,
                 })
        {
            RuleFor(limit).InclusiveBetween(0, MoneyRules.MaxLimit).Must(MoneyRules.HasCents)
                .WithMessage("'{PropertyName}' cannot have more than 2 decimal places.");
        }

        RuleFor(x => x.MaxParlayLegs).GreaterThanOrEqualTo(0);
        RuleFor(x => x.MinimumWager).GreaterThanOrEqualTo(0);
    }
}

public class UpdateCustomerCasinoLimitsRequestValidator : AbstractValidator<UpdateCustomerCasinoLimitsRequest>
{
    public UpdateCustomerCasinoLimitsRequestValidator()
    {
        RuleFor(x => x.CasinoWagerLimit).InclusiveBetween(0, MoneyRules.MaxLimit).Must(MoneyRules.HasCents)
            .WithMessage("'{PropertyName}' cannot have more than 2 decimal places.");
        RuleFor(x => x.CasinoCreditLimit).InclusiveBetween(0, MoneyRules.MaxLimit).Must(MoneyRules.HasCents)
            .WithMessage("'{PropertyName}' cannot have more than 2 decimal places.");
    }
}

public class UpdateCustomerSettleFigureRequestValidator : AbstractValidator<UpdateCustomerSettleFigureRequest>
{
    public UpdateCustomerSettleFigureRequestValidator() =>
        // A settle figure may be negative (the customer owes); it only has to fit the column.
        RuleFor(x => x.SettleFigure).InclusiveBetween(-MoneyRules.MaxLimit, MoneyRules.MaxLimit).Must(MoneyRules.HasCents)
            .WithMessage("'{PropertyName}' cannot have more than 2 decimal places.");
}

public class ReassignCustomerAgentRequestValidator : AbstractValidator<ReassignCustomerAgentRequest>
{
    public ReassignCustomerAgentRequestValidator() => RuleFor(x => x.NewAgentId).GreaterThan(0);
}

public class AwardFreePlayRequestValidator : AbstractValidator<AwardFreePlayRequest>
{
    public AwardFreePlayRequestValidator() : this(TimeProvider.System) { }

    internal AwardFreePlayRequestValidator(TimeProvider clock)
    {
        RuleFor(x => x.Amount).GreaterThan(0).LessThanOrEqualTo(TransactionLimits.MaxAmount).Must(MoneyRules.HasCents)
            .WithMessage("'{PropertyName}' cannot have more than 2 decimal places.");
        RuleFor(x => x.Description).NotNull().MaximumLength(200);
        RuleFor(x => x.ExpiresAt).Must(expires => expires is null || expires > clock.GetUtcNow().UtcDateTime)
            .WithMessage("'{PropertyName}' must be in the future.");
    }
}

public class AddCustomerCommentRequestValidator : AbstractValidator<AddCustomerCommentRequest>
{
    public AddCustomerCommentRequestValidator() => RuleFor(x => x.Body).NotEmpty().MaximumLength(2000);
}

public class BatchTransactionRequestValidator : AbstractValidator<BatchTransactionRequest>
{
    /// <summary>Same ceiling as <c>POST /api/transactions/batch</c>.</summary>
    public const int MaxLines = 200;

    public BatchTransactionRequestValidator()
    {
        RuleFor(x => x.Transactions).NotEmpty()
            .Must(lines => lines.Count <= MaxLines).WithMessage($"A batch cannot exceed {MaxLines} transactions.");
        RuleForEach(x => x.Transactions).ChildRules(line =>
        {
            line.RuleFor(l => l.CustomerId).GreaterThan(0);
            line.RuleFor(l => l.Type)
                .Must(type => string.Equals(type, "Credit", StringComparison.OrdinalIgnoreCase)
                           || string.Equals(type, "Debit", StringComparison.OrdinalIgnoreCase))
                .WithMessage("'{PropertyName}' must be Credit or Debit.");
            line.RuleFor(l => l.Amount).GreaterThan(0).LessThanOrEqualTo(TransactionLimits.MaxAmount)
                .Must(MoneyRules.HasCents).WithMessage("'{PropertyName}' cannot have more than 2 decimal places.");
            line.RuleFor(l => l.Note).MaximumLength(255);
        });
    }
}
