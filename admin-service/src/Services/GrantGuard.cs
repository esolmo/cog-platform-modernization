using AdminService.Common;
using AdminService.Services.AuthService;

namespace AdminService.Services;

/// <summary>
/// No granting beyond your own access. auth-service lets only the Admin role manage users and
/// roles, but it trusts admin-service, which lets anyone with <c>Users.Manage</c> /
/// <c>Roles.Manage</c> in. Without this check such a user could give themselves the Admin role,
/// or add permissions to a role they hold.
/// <list type="bullet">
/// <item>Administrators may grant anything (as at auth-service directly).</item>
/// <item>Anyone else may add only roles and permissions whose permissions they hold themselves,
/// and never the Admin role. Roles and permissions already present may stay.</item>
/// </list>
/// </summary>
public sealed class GrantGuard(ICurrentCaller caller, IAuthServiceClient authService)
{
    public const string Escalation = "ESCALATION";
    private const string AdminRole = "Admin";

    /// <summary>Checks the roles in <paramref name="requestedRoleIds"/> that the user does not hold yet.</summary>
    public async Task<Result<bool>> CheckRoleGrantAsync(
        IReadOnlyCollection<int>? requestedRoleIds, IReadOnlyCollection<string> currentRoleNames, CancellationToken ct)
    {
        if (caller.IsAdmin || requestedRoleIds is null || requestedRoleIds.Count == 0)
            return Allowed;

        var roles = await authService.GetRolesAsync(ct);
        if (!roles.IsSuccess)
            return Result<bool>.Failure(roles.Error!, roles.ErrorCode);

        // Unknown ids are left to auth-service (ROLE_NOT_FOUND).
        foreach (var role in roles.Value!.Where(r => requestedRoleIds.Contains(r.Id) && !currentRoleNames.Contains(r.Name)))
        {
            if (role.Name == AdminRole)
                return Refused($"Only administrators can grant the {AdminRole} role.");

            var missing = role.Permissions.Select(p => p.Name).Where(p => !caller.Permissions.Contains(p)).ToList();
            if (missing.Count > 0)
                return Refused($"You cannot grant role '{role.Name}': it carries permission(s) you do not have ({string.Join(", ", missing)}).");
        }

        return Allowed;
    }

    /// <summary>Checks the permissions in <paramref name="requestedPermissionIds"/> that the role does not have yet.</summary>
    public async Task<Result<bool>> CheckPermissionGrantAsync(
        IReadOnlyCollection<int> requestedPermissionIds, IReadOnlyCollection<int> currentPermissionIds, CancellationToken ct)
    {
        var added = requestedPermissionIds.Except(currentPermissionIds).ToList();
        if (caller.IsAdmin || added.Count == 0)
            return Allowed;

        var permissions = await authService.GetPermissionsAsync(ct);
        if (!permissions.IsSuccess)
            return Result<bool>.Failure(permissions.Error!, permissions.ErrorCode);

        var missing = permissions.Value!
            .Where(p => added.Contains(p.Id) && !caller.Permissions.Contains(p.Name))
            .Select(p => p.Name).ToList();
        return missing.Count > 0
            ? Refused($"You cannot grant permission(s) you do not have: {string.Join(", ", missing)}.")
            : Allowed;
    }

    private static Result<bool> Allowed => Result<bool>.Success(true);

    private static Result<bool> Refused(string message) => Result<bool>.Failure(message, Escalation);
}
