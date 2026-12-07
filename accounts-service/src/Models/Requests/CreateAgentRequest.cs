using FluentValidation;
using AccountsService.Entities;

namespace AccountsService.Models.Requests;

public class CreateAgentRequest
{
    public string    LoginName       { get; set; } = string.Empty;
    public string?   Name            { get; set; }
    public int?      ParentAgentId   { get; set; }
    public AgentType AgentType       { get; set; } = AgentType.Agent;
    public decimal   CreditLimitMax  { get; set; }
    public decimal   WagerLimitMax   { get; set; }

    // Commission
    public CommissionType CommissionType { get; set; } = CommissionType.WeeklyProfit;
    public decimal        CommissionRate { get; set; } = 50m;  // default 50 %

    public string    CreatedBy       { get; set; } = string.Empty;
}

/// <summary>
/// Refuses agents that could not be stored or signed in: the login name must fit the 10-character
/// column and meet auth-service's 3-character minimum (its login is provisioned from it).
/// </summary>
public class CreateAgentRequestValidator : AbstractValidator<CreateAgentRequest>
{
    public CreateAgentRequestValidator()
    {
        RuleFor(x => x.LoginName).MustBeAccountLoginName();
        RuleFor(x => x.Name).MaximumLength(100);
        RuleFor(x => x.ParentAgentId).GreaterThan(0).When(x => x.ParentAgentId.HasValue);
        RuleFor(x => x.AgentType).IsInEnum();
        RuleFor(x => x.CreditLimitMax).GreaterThanOrEqualTo(0);
        RuleFor(x => x.WagerLimitMax).GreaterThanOrEqualTo(0);
        RuleFor(x => x.CommissionType).IsInEnum();
        RuleFor(x => x.CommissionRate).InclusiveBetween(0, 100);
    }
}
