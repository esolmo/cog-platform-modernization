using AuthService.Entities;

namespace AuthService.Services;

/// <summary>
/// The roles and permissions a user actually holds: those of their <b>active</b> roles.
/// Tokens, login responses and the users API all read access through here, so deactivating
/// a role takes it away everywhere at the next login or token refresh.
/// Expects <c>UserRoles.Role</c> (and, for permissions, <c>Role.RolePermissions.Permission</c>)
/// to be loaded.
/// </summary>
public static class EffectiveAccess
{
    public static List<string> RoleNames(ApplicationUser user) =>
        ActiveRoles(user).Select(r => r.Name).ToList();

    public static List<string> PermissionNames(ApplicationUser user) =>
        ActiveRoles(user)
            .SelectMany(r => r.RolePermissions)
            .Select(rp => rp.Permission.Name)
            .Distinct()
            .ToList();

    private static IEnumerable<Role> ActiveRoles(ApplicationUser user) =>
        user.UserRoles.Select(ur => ur.Role).Where(r => r.IsActive);
}
