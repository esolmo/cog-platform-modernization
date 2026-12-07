using FluentValidation;
using AccountsService.Entities;

namespace AccountsService.Models.Requests;

public class CreateCustomerRequest
{
    public string   LoginName           { get; set; } = string.Empty;
    public string?  AlternateLoginName  { get; set; }
    public int      AgentId             { get; set; }
    public string?  Email               { get; set; }
    public string?  Phone               { get; set; }
    public OddsFormat OddsFormat        { get; set; } = OddsFormat.American;
    public decimal  CreditLimit         { get; set; }
    public decimal  WagerLimit          { get; set; }
    public decimal  MaxStraightWager    { get; set; }
    public decimal  MaxParlayWager      { get; set; }
    public decimal  MaxParlayPayout     { get; set; }
    public decimal  MaxTeaserWager      { get; set; }
    public decimal  MaxIfBetWager       { get; set; }
    public decimal  HardCreditLimit     { get; set; }
    public string   CreatedBy           { get; set; } = string.Empty;
}

/// <summary>Refuses customers that could not be stored or signed in (see <see cref="AccountLoginNameRules"/>).</summary>
public class CreateCustomerRequestValidator : AbstractValidator<CreateCustomerRequest>
{
    public CreateCustomerRequestValidator()
    {
        RuleFor(x => x.LoginName).MustBeAccountLoginName();
        RuleFor(x => x.AlternateLoginName).MaximumLength(20);
        RuleFor(x => x.AgentId).GreaterThan(0);
        RuleFor(x => x.Email).EmailAddress().MaximumLength(200).When(x => !string.IsNullOrEmpty(x.Email));
        RuleFor(x => x.Phone).MaximumLength(50);
        RuleFor(x => x.OddsFormat).IsInEnum();
        RuleFor(x => x.CreditLimit).GreaterThanOrEqualTo(0);
        RuleFor(x => x.WagerLimit).GreaterThanOrEqualTo(0);
        RuleFor(x => x.MaxStraightWager).GreaterThanOrEqualTo(0);
        RuleFor(x => x.MaxParlayWager).GreaterThanOrEqualTo(0);
        RuleFor(x => x.MaxParlayPayout).GreaterThanOrEqualTo(0);
        RuleFor(x => x.MaxTeaserWager).GreaterThanOrEqualTo(0);
        RuleFor(x => x.MaxIfBetWager).GreaterThanOrEqualTo(0);
        RuleFor(x => x.HardCreditLimit).GreaterThanOrEqualTo(0);
    }
}
