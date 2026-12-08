using System.ComponentModel.DataAnnotations;
using AlertsService.Entities;

namespace AlertsService.Models;

public record AlertTicketDto(
    int Id,
    int WagerNumber,
    int AgentId,
    string CustomerLoginName,
    string InetWagerNumber,
    string WagerType,
    decimal Amount,
    string Description,
    bool IsVipAlert,
    bool IsSharpAction,
    bool IsSquareAction,
    DateTime InsertedAt,
    IReadOnlyList<AttributeDto> Attributes,
    IReadOnlyList<AlertDetailDto> Details
);

public record AlertDetailDto(
    string Description,
    string SportKey,
    IReadOnlyList<AttributeDto> Attributes
);

public record AttributeDto(string Name, string Value);

public record AlertFilterRequest(
    int AgentId,
    int LastWagerNumber,
    string TypesFilter,
    bool ShowSharp,
    bool ShowSquare,
    string SportsFilter,
    decimal FilterAmount,
    string? EmailAddress
);

public record BroadcastAlertRequest(
    string AgentLoginName,
    AlertTicketDto Alert
);

public record VipSettingsDto(
    IReadOnlyList<CustomerRefDto> Customers,
    string Email
);

public record CustomerRefDto(int Id, string LoginName);

/// <summary>Replaces an agent's VIP list and notification address. A blank or null Email turns VIP emails off.</summary>
public record UpdateVipRequest(
    [Range(1, int.MaxValue)] int AgentId,
    [MaxLength(UpdateVipRequest.MaxCustomers)] IReadOnlyList<VipCustomerRequest> Customers,
    [StringLength(200)] string? Email
) : IValidatableObject
{
    public const int MaxCustomers = 500;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        // A bare address only: no display name, nothing a mail header could be built around.
        if (!string.IsNullOrWhiteSpace(Email)
            && !(System.Net.Mail.MailAddress.TryCreate(Email, out var parsed) && parsed.Address == Email.Trim() && parsed.DisplayName.Length == 0))
            yield return new ValidationResult("Email must be a plain email address.", [nameof(Email)]);
    }
}

public record VipCustomerRequest(
    [Range(1, int.MaxValue)] int Id,
    [StringLength(20, MinimumLength = 1)] string LoginName
);

public record CreateAlertRequest(
    [Range(1, int.MaxValue)] int WagerNumber,
    [Range(1, int.MaxValue)] int AgentId,
    [Range(1, int.MaxValue)] int CustomerId,
    [StringLength(20, MinimumLength = 1)] string CustomerLoginName,
    [StringLength(50, MinimumLength = 1)] string InetWagerNumber,
    [EnumDataType(typeof(WagerType))] int WagerType,
    [EnumDataType(typeof(AlertType))] int AlertType,
    [Range(typeof(decimal), "0", "9999999999999999.99", ParseLimitsInInvariantCulture = true)] decimal Amount,
    [StringLength(500)] string Description,
    DateTime ExpiresAt
) : IValidatableObject
{
    /// <summary>ExpiresAt in UTC: a time with an offset is converted, one without is taken as UTC.</summary>
    public DateTime ExpiresAtUtc() => ExpiresAt.Kind switch
    {
        DateTimeKind.Unspecified => DateTime.SpecifyKind(ExpiresAt, DateTimeKind.Utc),
        _                        => ExpiresAt.ToUniversalTime(),
    };

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (ExpiresAtUtc() <= DateTime.UtcNow)
            yield return new ValidationResult("ExpiresAt must be in the future.", [nameof(ExpiresAt)]);
    }
}
