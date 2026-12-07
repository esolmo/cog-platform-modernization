using FluentValidation;
using AccountsService.Entities;

namespace AccountsService.Models.Requests;

public class UpdateCustomerRequest
{
    public string?    AlternateLoginName  { get; set; }
    public string?    Email               { get; set; }
    public string?    Phone               { get; set; }
    public OddsFormat? OddsFormat         { get; set; }
    public bool?      InstantActionEnabled { get; set; }
    public string     UpdatedBy           { get; set; } = string.Empty;
}

/// <summary>Refuses values the Customer columns cannot hold.</summary>
public class UpdateCustomerRequestValidator : AbstractValidator<UpdateCustomerRequest>
{
    public UpdateCustomerRequestValidator()
    {
        RuleFor(x => x.AlternateLoginName).MaximumLength(20);
        RuleFor(x => x.Email).EmailAddress().MaximumLength(200).When(x => !string.IsNullOrEmpty(x.Email));
        RuleFor(x => x.Phone).MaximumLength(50);
        RuleFor(x => x.OddsFormat).IsInEnum().When(x => x.OddsFormat.HasValue);
    }
}
