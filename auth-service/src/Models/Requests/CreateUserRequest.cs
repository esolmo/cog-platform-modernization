using AuthService.Entities;
using FluentValidation;

namespace AuthService.Models.Requests;

public class CreateUserRequest
{
    public required string LoginName    { get; set; }
    public required string Password     { get; set; }
    public string?         Email        { get; set; }
    public string?         FirstName    { get; set; }
    public string?         LastName     { get; set; }
    public UserType        UserType     { get; set; } = UserType.Agent;
    public int?            DomainEntityId { get; set; }
    public string?         MaxLevel     { get; set; }
    public List<int>       RoleIds      { get; set; } = [];
    /// <summary>Role names to assign (resolved to IDs at creation time). Used by inter-service provisioning.</summary>
    public List<string>    RoleNames    { get; set; } = [];
}

public class CreateUserRequestValidator : AbstractValidator<CreateUserRequest>
{
    public CreateUserRequestValidator()
    {
        RuleFor(x => x.LoginName).NotEmpty().MinimumLength(3).MaximumLength(100);
        RuleFor(x => x.Password).MustBeStrongPassword();
        RuleFor(x => x.Email).EmailAddress().MaximumLength(200).When(x => x.Email is not null);
        RuleFor(x => x.FirstName).MaximumLength(100);
        RuleFor(x => x.LastName).MaximumLength(100);
        RuleFor(x => x.MaxLevel).MaximumLength(50);
        RuleFor(x => x.UserType).IsInEnum();
        RuleFor(x => x.DomainEntityId).GreaterThan(0).When(x => x.DomainEntityId.HasValue);
    }
}
