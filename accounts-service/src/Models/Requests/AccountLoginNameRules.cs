using FluentValidation;

namespace AccountsService.Models.Requests;

/// <summary>
/// Login names of agents and customers: 3 to 10 letters, digits, '.', '_' or '-'.
/// 10 is the Agent/Customer column width (legacy COGDB); 3 is auth-service's minimum, so a shorter
/// name would create an account whose sign-in cannot be provisioned.
/// </summary>
public static class AccountLoginNameRules
{
    public const int MinLength = 3;
    public const int MaxLength = 10;

    public static IRuleBuilderOptions<T, string> MustBeAccountLoginName<T>(this IRuleBuilderInitial<T, string> rule) =>
        rule.Cascade(CascadeMode.Stop)
            .NotEmpty()
            .Length(MinLength, MaxLength)
            .Matches("^[A-Za-z0-9._-]+$")
            .WithMessage("'{PropertyName}' may contain only letters, digits, '.', '_' and '-'.");
}
