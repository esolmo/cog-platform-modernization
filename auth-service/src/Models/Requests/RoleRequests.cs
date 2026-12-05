using FluentValidation;

namespace AuthService.Models.Requests;

public class CreateRoleRequest
{
    public required string Name          { get; set; }
    public string?         Description   { get; set; }
    public List<int>       PermissionIds { get; set; } = [];
}

public class CreateRoleRequestValidator : AbstractValidator<CreateRoleRequest>
{
    public CreateRoleRequestValidator()
    {
        // Role names travel in tokens as claims and are matched by [Authorize(Roles=...)],
        // so keep them to plain identifiers.
        RuleFor(x => x.Name).NotEmpty().MaximumLength(50)
            .Matches(@"^[A-Za-z][A-Za-z0-9_]*$")
            .WithMessage("Role name must start with a letter and contain only letters, digits and underscores.");
        RuleFor(x => x.Description).MaximumLength(500);
        RuleForEach(x => x.PermissionIds).GreaterThan(0);
    }
}

/// <summary>The name cannot change: tokens and policies refer to roles by name.</summary>
public class UpdateRoleRequest
{
    public string?   Description   { get; set; }
    public bool      IsActive      { get; set; } = true;
    public List<int> PermissionIds { get; set; } = [];
}

public class UpdateRoleRequestValidator : AbstractValidator<UpdateRoleRequest>
{
    public UpdateRoleRequestValidator()
    {
        RuleFor(x => x.Description).MaximumLength(500);
        RuleForEach(x => x.PermissionIds).GreaterThan(0);
    }
}
