using FluentValidation;

namespace AccountsService.Models.Requests;

public class UpdateCreditLimitRequest
{
    public decimal CreditLimit      { get; set; }
    public decimal WagerLimit       { get; set; }
    public decimal HardCreditLimit  { get; set; }
    public string  UpdatedBy        { get; set; } = string.Empty;
}

public class UpdateCreditLimitRequestValidator : AbstractValidator<UpdateCreditLimitRequest>
{
    public UpdateCreditLimitRequestValidator()
    {
        RuleFor(x => x.CreditLimit).GreaterThanOrEqualTo(0);
        RuleFor(x => x.WagerLimit).GreaterThanOrEqualTo(0);
        RuleFor(x => x.HardCreditLimit).GreaterThanOrEqualTo(0);
    }
}
