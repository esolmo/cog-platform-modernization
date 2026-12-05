using AuthService.Data;
using AuthService.Entities;
using AuthService.Models.Requests;
using AuthService.Models.Responses;
using Cog.Domain.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace AuthService.Services;

public interface IRoleService
{
    Task<IReadOnlyList<RoleResponse>> GetRolesAsync(CancellationToken ct);
    Task<Result<RoleResponse>> GetRoleAsync(int roleId, CancellationToken ct);
    Task<Result<RoleResponse>> CreateRoleAsync(CreateRoleRequest request, string createdBy, CancellationToken ct);
    Task<Result<RoleResponse>> UpdateRoleAsync(int roleId, UpdateRoleRequest request, string updatedBy, CancellationToken ct);
    Task<Result> DeleteRoleAsync(int roleId, string deletedBy, CancellationToken ct);
    Task<IReadOnlyList<PermissionResponse>> GetPermissionsAsync(CancellationToken ct);
}

/// <summary>
/// Roles and their permissions. Changes reach users at their next login or token refresh,
/// which rebuild the claims from the database.
/// </summary>
public class RoleService(AuthDbContext db, ILogger<RoleService> logger) : IRoleService
{
    public async Task<IReadOnlyList<RoleResponse>> GetRolesAsync(CancellationToken ct)
    {
        var roles = await RolesWithPermissions().OrderBy(r => r.Name).ToListAsync(ct);
        var userCounts = await UserCountsAsync(ct);
        return roles.Select(r => Map(r, userCounts.GetValueOrDefault(r.Id))).ToList();
    }

    public async Task<Result<RoleResponse>> GetRoleAsync(int roleId, CancellationToken ct)
    {
        var role = await RolesWithPermissions().FirstOrDefaultAsync(r => r.Id == roleId, ct);
        if (role is null) return Result<RoleResponse>.Failure("Role not found", "NOT_FOUND");

        var userCount = await db.UserRoles.CountAsync(ur => ur.RoleId == roleId, ct);
        return Result<RoleResponse>.Success(Map(role, userCount));
    }

    public async Task<Result<RoleResponse>> CreateRoleAsync(CreateRoleRequest request, string createdBy, CancellationToken ct)
    {
        if (await db.Roles.AnyAsync(r => r.Name == request.Name, ct))
            return Result<RoleResponse>.Failure($"Role '{request.Name}' already exists", "DUPLICATE_ROLE");

        var permissions = await ResolvePermissionsAsync(request.PermissionIds, ct);
        if (!permissions.IsSuccess)
            return Result<RoleResponse>.Failure(permissions.Error!, permissions.ErrorCode!);

        var role = new Role
        {
            Name         = request.Name,
            Description  = request.Description,
            IsActive     = true,
            IsSystemRole = false,
            CreatedBy    = createdBy
        };
        foreach (var permission in permissions.Value!)
            role.RolePermissions.Add(new RolePermission { PermissionId = permission.Id });

        db.Roles.Add(role);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            // Lost a race with a concurrent create of the same name: the unique index decided.
            return Result<RoleResponse>.Failure($"Role '{request.Name}' already exists", "DUPLICATE_ROLE");
        }

        logger.LogInformation("Role {RoleName} (ID {RoleId}) created by {CreatedBy} with permissions [{Permissions}]",
            role.Name, role.Id, createdBy, string.Join(", ", permissions.Value!.Select(p => p.Name)));
        return await GetRoleAsync(role.Id, ct);
    }

    public async Task<Result<RoleResponse>> UpdateRoleAsync(
        int roleId, UpdateRoleRequest request, string updatedBy, CancellationToken ct)
    {
        var role = await db.Roles.Include(r => r.RolePermissions).FirstOrDefaultAsync(r => r.Id == roleId, ct);
        if (role is null) return Result<RoleResponse>.Failure("Role not found", "NOT_FOUND");

        // The validator requires both; called directly, a missing value keeps the current one.
        var isActive = request.IsActive ?? role.IsActive;
        var permissionIds = request.PermissionIds ?? role.RolePermissions.Select(rp => rp.PermissionId).ToList();

        if (role.IsSystemRole && !isActive)
            return Result<RoleResponse>.Failure("System roles cannot be deactivated", "SYSTEM_ROLE");

        var permissions = await ResolvePermissionsAsync(permissionIds, ct);
        if (!permissions.IsSuccess)
            return Result<RoleResponse>.Failure(permissions.Error!, permissions.ErrorCode!);

        var newPermissionIds = permissions.Value!.Select(p => p.Id).ToHashSet();
        foreach (var removed in role.RolePermissions.Where(rp => !newPermissionIds.Contains(rp.PermissionId)).ToList())
            role.RolePermissions.Remove(removed);
        var currentPermissionIds = role.RolePermissions.Select(rp => rp.PermissionId).ToHashSet();
        foreach (var addedId in newPermissionIds.Where(id => !currentPermissionIds.Contains(id)))
            role.RolePermissions.Add(new RolePermission { RoleId = roleId, PermissionId = addedId });

        role.Description = request.Description;
        role.IsActive    = isActive;
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Role {RoleName} (ID {RoleId}) updated by {UpdatedBy}: active={IsActive}, permissions [{Permissions}]",
            role.Name, roleId, updatedBy, role.IsActive, string.Join(", ", permissions.Value!.Select(p => p.Name)));
        return await GetRoleAsync(roleId, ct);
    }

    /// <summary>
    /// Deleting a role that users still hold would silently take their access away (the join
    /// rows cascade), so it is refused: remove the role from those users, or deactivate it.
    /// </summary>
    public async Task<Result> DeleteRoleAsync(int roleId, string deletedBy, CancellationToken ct)
    {
        var role = await db.Roles.FindAsync([roleId], ct);
        if (role is null) return Result.Failure("Role not found", "NOT_FOUND");

        if (role.IsSystemRole)
            return Result.Failure("System roles cannot be deleted", "SYSTEM_ROLE");

        var holders = await db.UserRoles.CountAsync(ur => ur.RoleId == roleId, ct);
        if (holders > 0)
            return Result.Failure($"Role is assigned to {holders} user(s); remove it from them or deactivate it", "ROLE_IN_USE");

        db.Roles.Remove(role);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Role {RoleName} (ID {RoleId}) deleted by {DeletedBy}", role.Name, roleId, deletedBy);
        return Result.Success();
    }

    public async Task<IReadOnlyList<PermissionResponse>> GetPermissionsAsync(CancellationToken ct) =>
        await db.Permissions
            .OrderBy(p => p.Category).ThenBy(p => p.Name)
            .Select(p => new PermissionResponse(p.Id, p.Name, p.Category, p.Description))
            .ToListAsync(ct);

    private static bool IsUniqueConstraintViolation(DbUpdateException ex) =>
        ex.InnerException is SqlException { Number: 2601 or 2627 };

        private IQueryable<Role> RolesWithPermissions() =>
        db.Roles.AsNoTracking().Include(r => r.RolePermissions).ThenInclude(rp => rp.Permission);

    private async Task<Dictionary<int, int>> UserCountsAsync(CancellationToken ct) =>
        await db.UserRoles
            .GroupBy(ur => ur.RoleId)
            .Select(g => new { RoleId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.RoleId, x => x.Count, ct);

    private async Task<Result<List<Permission>>> ResolvePermissionsAsync(IEnumerable<int> permissionIds, CancellationToken ct)
    {
        var ids = permissionIds.Distinct().ToList();
        var permissions = await db.Permissions.Where(p => ids.Contains(p.Id)).ToListAsync(ct);
        var unknown = ids.Except(permissions.Select(p => p.Id)).ToList();
        return unknown.Count > 0
            ? Result<List<Permission>>.Failure($"Unknown permission(s): {string.Join(", ", unknown)}", "PERMISSION_NOT_FOUND")
            : Result<List<Permission>>.Success(permissions);
    }

    private static RoleResponse Map(Role role, int userCount) => new(
        role.Id,
        role.Name,
        role.Description,
        role.IsActive,
        role.IsSystemRole,
        role.RolePermissions
            .Select(rp => new PermissionResponse(rp.Permission.Id, rp.Permission.Name, rp.Permission.Category, rp.Permission.Description))
            .OrderBy(p => p.Category).ThenBy(p => p.Name)
            .ToList(),
        userCount);
}
