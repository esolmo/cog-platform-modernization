using FluentValidation;

namespace AuthService.Models.Requests;

/// <summary>
/// Replaces a user's profile. Login name and user type cannot change: other services key on
/// them. <see cref="IsActive"/> is required, so a request that forgets it cannot re-activate a
/// deactivated account. <see cref="RoleIds"/> replaces the user's roles when given; null leaves
/// them as they are.
/// </summary>
public class UpdateUserRequest
{
    public string?    Email     { get; set; }
    public string?    FirstName { get; set; }
    public string?    LastName  { get; set; }
    public string?    MaxLevel  { get; set; }
    public bool?      IsActive  { get; set; }
    public List<int>? RoleIds   { get; set; }
}

public class UpdateUserRequestValidator : AbstractValidator<UpdateUserRequest>
{
    public UpdateUserRequestValidator()
    {
        RuleFor(x => x.Email).EmailAddress().MaximumLength(200).When(x => x.Email is not null);
        RuleFor(x => x.FirstName).MaximumLength(100);
        RuleFor(x => x.LastName).MaximumLength(100);
        RuleFor(x => x.MaxLevel).MaximumLength(50);
        RuleFor(x => x.IsActive).NotNull().WithMessage("isActive is required.");
        RuleForEach(x => x.RoleIds).GreaterThan(0);
    }
}

/// <summary>Replaces a user's roles and nothing else (send [] to remove all).</summary>
public class SetRolesRequest
{
    public List<int>? RoleIds { get; set; }
}

public class SetRolesRequestValidator : AbstractValidator<SetRolesRequest>
{
    public SetRolesRequestValidator()
    {
        RuleFor(x => x.RoleIds).NotNull().WithMessage("roleIds is required (send [] to remove all).");
        RuleForEach(x => x.RoleIds).GreaterThan(0);
    }
}

/// <summary>An administrator sets a new password without knowing the current one.</summary>
public class ResetPasswordRequest
{
    public required string NewPassword { get; set; }
}

public class ResetPasswordRequestValidator : AbstractValidator<ResetPasswordRequest>
{
    public ResetPasswordRequestValidator() => RuleFor(x => x.NewPassword).MustBeStrongPassword();
}
