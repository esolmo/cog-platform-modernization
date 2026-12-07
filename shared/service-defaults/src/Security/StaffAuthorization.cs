using Microsoft.AspNetCore.Authorization;

namespace Cog.ServiceDefaults.Security;

/// <summary>
/// Policies that admit the roles an endpoint has always admitted, plus staff (Employee) logins
/// holding one of the endpoint's permissions. Staff roles are editable in auth-service, so their
/// rights follow the permissions an administrator gives them rather than a hard-coded role list.
/// </summary>
public static class StaffAuthorization
{
    /// <summary>
    /// The caller is in one of <paramref name="roles"/>, or is staff holding one of
    /// <paramref name="permissions"/> (<see cref="CogPrincipal.HasStaffPermission"/>).
    /// </summary>
    public static AuthorizationPolicyBuilder RequireRoleOrStaffPermission(
        this AuthorizationPolicyBuilder policy, IReadOnlyCollection<string> roles, params string[] permissions)
    {
        ArgumentNullException.ThrowIfNull(roles);
        if (permissions.Length == 0)
            throw new ArgumentException("At least one permission is required.", nameof(permissions));

        return policy
            .RequireAuthenticatedUser()
            .RequireAssertion(ctx =>
            {
                var caller = ctx.User.ToCogPrincipal();
                return roles.Any(caller.IsInRole) || caller.HasStaffPermission(permissions);
            });
    }
}
