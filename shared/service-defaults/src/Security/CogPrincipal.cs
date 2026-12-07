using System.Security.Claims;
using Microsoft.AspNetCore.Http;

namespace Cog.ServiceDefaults.Security;

/// <summary>
/// Typed view of the authenticated caller, built from the access-token claims.
/// <para>
/// <see cref="CustomerId"/> and <see cref="AgentId"/> are only set when <c>user_type</c>
/// says what <c>domain_id</c> refers to, so an agent token can never act as the customer
/// that happens to share its id (and vice versa).
/// </para>
/// </summary>
public sealed class CogPrincipal
{
    public static readonly CogPrincipal Anonymous = new(false, null, string.Empty, CogUserType.Unknown, null, [], []);

    private readonly HashSet<string> _roles;
    private readonly HashSet<string> _permissions;

    private CogPrincipal(
        bool isAuthenticated, int? userId, string loginName,
        CogUserType userType, int? domainId, IEnumerable<string> roles, IEnumerable<string> permissions)
    {
        IsAuthenticated = isAuthenticated;
        UserId          = userId;
        LoginName       = loginName;
        UserType        = userType;
        DomainId        = domainId;
        _roles          = new HashSet<string>(roles, StringComparer.Ordinal);
        _permissions    = new HashSet<string>(permissions, StringComparer.Ordinal);
    }

    public bool        IsAuthenticated { get; }
    /// <summary>auth-service user id (the <c>sub</c> claim). Null for service tokens.</summary>
    public int?        UserId          { get; }
    public string      LoginName       { get; }
    public CogUserType UserType        { get; }
    /// <summary>Raw <c>domain_id</c>. Prefer <see cref="CustomerId"/> / <see cref="AgentId"/>.</summary>
    public int?        DomainId        { get; }
    public IReadOnlySet<string> Roles  => _roles;
    /// <summary>The <c>permission</c> claims (<see cref="CogPermissions"/>) granted by the caller's roles.</summary>
    public IReadOnlySet<string> Permissions => _permissions;

    public bool IsAdmin    => _roles.Contains(CogRoles.Admin);
    public bool IsService  => UserType == CogUserType.Service && _roles.Contains(CogRoles.Service);
    public bool IsCustomer => UserType == CogUserType.Customer;
    public bool IsAgent    => UserType == CogUserType.Agent;
    public bool IsEmployee => UserType == CogUserType.Employee;

    /// <summary>Admins and internal services are not tied to one agent hierarchy.</summary>
    public bool HasUnrestrictedAccess => IsAdmin || IsService;

    /// <summary>The caller's own customer id — only for customer logins.</summary>
    public int? CustomerId => IsCustomer ? DomainId : null;

    /// <summary>The caller's own agent id — only for agent logins.</summary>
    public int? AgentId => IsAgent ? DomainId : null;

    /// <summary>Name to record in audit columns (CreatedBy, UpdatedBy, VerifiedBy, ...).</summary>
    public string AuditName => string.IsNullOrWhiteSpace(LoginName) ? "system" : LoginName;

    public bool IsInRole(string role) => _roles.Contains(role);

    public bool IsInAnyRole(params string[] roles) => roles.Any(_roles.Contains);

    public bool HasPermission(string permission) => _permissions.Contains(permission);

    /// <summary>
    /// A staff (Employee) login holding any of <paramref name="permissions"/>. Staff act for the
    /// whole book, not for one hierarchy, so only Employee tokens qualify: agent and customer
    /// tokens carry permissions too (Wagers.Read, Accounts.Read, ...), but theirs are limited to
    /// their own hierarchy or account, which role-based checks already enforce.
    /// <para>
    /// An Employee token that also holds an agent or customer role is refused: those roles' many
    /// permissions are meant for one hierarchy or account, and would otherwise apply to the whole
    /// book. A token cannot say which role a permission came from, so the token gets none.
    /// </para>
    /// </summary>
    public bool HasStaffPermission(params string[] permissions) =>
        IsStaff && permissions.Any(_permissions.Contains);

    /// <summary>An Employee login holding no agent or customer role (see <see cref="HasStaffPermission"/>).</summary>
    public bool IsStaff =>
        IsEmployee && !_roles.Overlaps(CogRoles.AgentRoles) && !_roles.Contains(CogRoles.CustomerWeb);

    public static CogPrincipal FromClaims(ClaimsPrincipal? user)
    {
        if (user?.Identity?.IsAuthenticated != true)
            return Anonymous;

        // JwtBearer maps "sub" to NameIdentifier by default; accept either.
        var subject = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue(CogClaimTypes.Subject);
        int? userId = int.TryParse(subject, out var parsedUserId) ? parsedUserId : null;

        var userType = Enum.TryParse<CogUserType>(user.FindFirstValue(CogClaimTypes.UserType), ignoreCase: true, out var parsedType)
            && Enum.IsDefined(parsedType)
                ? parsedType
                : CogUserType.Unknown;

        int? domainId = int.TryParse(user.FindFirstValue(CogClaimTypes.DomainId), out var parsedDomainId)
            ? parsedDomainId
            : null;

        var roles = user.FindAll(ClaimTypes.Role).Select(c => c.Value)
            .Concat(user.FindAll("role").Select(c => c.Value));

        var permissions = user.FindAll(CogClaimTypes.Permission).Select(c => c.Value);

        return new CogPrincipal(
            isAuthenticated: true,
            userId,
            user.FindFirstValue(CogClaimTypes.LoginName) ?? string.Empty,
            userType,
            domainId,
            roles,
            permissions);
    }
}

public interface ICurrentPrincipalAccessor
{
    CogPrincipal Current { get; }
}

public sealed class HttpContextCurrentPrincipalAccessor(IHttpContextAccessor httpContextAccessor) : ICurrentPrincipalAccessor
{
    public CogPrincipal Current => CogPrincipal.FromClaims(httpContextAccessor.HttpContext?.User);
}

public static class ClaimsPrincipalExtensions
{
    /// <summary>Typed view of the caller. Cheap — safe to call per request.</summary>
    public static CogPrincipal ToCogPrincipal(this ClaimsPrincipal? user) => CogPrincipal.FromClaims(user);
}
