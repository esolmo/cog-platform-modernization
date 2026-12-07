using FluentValidation;
using AccountsService.Entities;

namespace AccountsService.Models.Requests;

public class UpdateAgentRequest
{
    public string?   Name            { get; set; }
    public decimal?  CreditLimitMax  { get; set; }
    public decimal?  WagerLimitMax   { get; set; }
    public CommissionType? CommissionType { get; set; }
    public decimal?  CommissionRate  { get; set; }
    public string    UpdatedBy       { get; set; } = string.Empty;
}

public class UpdateAgentCreditLimitsRequest
{
    public decimal   CreditLimitMax  { get; set; }
    public decimal   WagerLimitMax   { get; set; }
    public string    UpdatedBy       { get; set; } = string.Empty;
}

public class MoveAgentRequest
{
    public int       NewParentAgentId { get; set; }
    public string    UpdatedBy        { get; set; } = string.Empty;
}

/// <summary>Refuses values the Agent columns cannot hold or the business does not allow.</summary>
public class UpdateAgentRequestValidator : AbstractValidator<UpdateAgentRequest>
{
    public UpdateAgentRequestValidator()
    {
        RuleFor(x => x.Name).MaximumLength(100);
        RuleFor(x => x.CreditLimitMax).GreaterThanOrEqualTo(0).When(x => x.CreditLimitMax.HasValue);
        RuleFor(x => x.WagerLimitMax).GreaterThanOrEqualTo(0).When(x => x.WagerLimitMax.HasValue);
        RuleFor(x => x.CommissionType).IsInEnum().When(x => x.CommissionType.HasValue);
        RuleFor(x => x.CommissionRate).InclusiveBetween(0, 100).When(x => x.CommissionRate.HasValue);
    }
}

public class UpdateAgentCreditLimitsRequestValidator : AbstractValidator<UpdateAgentCreditLimitsRequest>
{
    public UpdateAgentCreditLimitsRequestValidator()
    {
        RuleFor(x => x.CreditLimitMax).GreaterThanOrEqualTo(0);
        RuleFor(x => x.WagerLimitMax).GreaterThanOrEqualTo(0);
    }
}

public class MoveAgentRequestValidator : AbstractValidator<MoveAgentRequest>
{
    public MoveAgentRequestValidator() => RuleFor(x => x.NewParentAgentId).GreaterThan(0);
}
