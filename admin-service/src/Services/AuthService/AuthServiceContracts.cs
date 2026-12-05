namespace AdminService.Services.AuthService;

// The JSON auth-service's /api/users, /api/roles and /api/permissions exchange (camelCase).
// Only the fields admin-service uses are declared.

public sealed record AuthUser(
    int Id,
    string LoginName,
    string? Email,
    string? FirstName,
    string? LastName,
    string UserType,
    bool IsActive,
    string? MaxLevel,
    DateTime CreatedAt,
    DateTime? LastLoginAt,
    IReadOnlyList<string> Roles);

public sealed record AuthUserPage(IReadOnlyList<AuthUser> Items, int TotalCount, int Page, int PageSize);

public sealed record AuthPermission(int Id, string Name, string Category, string? Description);

public sealed record AuthRole(
    int Id,
    string Name,
    string? Description,
    bool IsActive,
    bool IsSystemRole,
    IReadOnlyList<AuthPermission> Permissions,
    int UserCount);

/// <summary>Staff logins are <c>Employee</c> users in auth-service.</summary>
public sealed record AuthCreateUser(
    string LoginName,
    string Password,
    string? Email,
    string? FirstName,
    string? LastName,
    string? MaxLevel,
    IReadOnlyList<int> RoleIds)
{
    public string UserType => AuthUserTypes.Employee;
}

/// <summary>Replaces the profile: every field is sent, nulls included.</summary>
public sealed record AuthUpdateUser(
    string? Email,
    string? FirstName,
    string? LastName,
    string? MaxLevel,
    bool IsActive,
    IReadOnlyList<int>? RoleIds);

public sealed record AuthCreateRole(string Name, string? Description, IReadOnlyList<int> PermissionIds);

public sealed record AuthUpdateRole(string? Description, bool IsActive, IReadOnlyList<int> PermissionIds);

public static class AuthUserTypes
{
    public const string Employee = "Employee";
}

/// <summary>
/// Error codes from <see cref="IAuthServiceClient"/>. auth-service's own codes
/// (<c>NOT_FOUND</c>, <c>DUPLICATE_LOGIN</c>, <c>LAST_ADMIN</c>, <c>DUPLICATE_ROLE</c>,
/// <c>SYSTEM_ROLE</c>, <c>ROLE_IN_USE</c>, <c>PERMISSION_NOT_FOUND</c>, ...) pass through.
/// </summary>
public static class AuthErrorCodes
{
    public const string NotFound = "NOT_FOUND";

    /// <summary>auth-service rejected the request's content (400 without a code).</summary>
    public const string InvalidRequest = "INVALID_REQUEST";

    /// <summary>auth-service refused admin-service itself (401/403): a configuration error.</summary>
    public const string Rejected = "AUTH_REJECTED";

    /// <summary>auth-service could not be reached, timed out or failed (5xx).</summary>
    public const string Unavailable = "AUTH_UNAVAILABLE";
}
