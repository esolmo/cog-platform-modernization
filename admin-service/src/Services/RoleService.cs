using System.Text.Json;
using AdminService.Common;
using AdminService.Models;
using AdminService.Services.AuthService;

namespace AdminService.Services;

public interface IRoleService
{
    Task<Result<IReadOnlyList<RoleDto>>> GetRolesAsync(CancellationToken ct = default);
    Task<Result<RoleDto>> GetRoleAsync(int roleId, CancellationToken ct = default);
    Task<Result<IReadOnlyList<PermissionDto>>> GetPermissionsAsync(CancellationToken ct = default);
    Task<Result<RoleDto>> CreateRoleAsync(CreateRoleRequest request, int createdByUserId, CancellationToken ct = default);
    Task<Result<RoleDto>> UpdateRoleAsync(int roleId, UpdateRoleRequest request, int updatedByUserId, CancellationToken ct = default);
    Task<Result<bool>> DeleteRoleAsync(int roleId, int deletedByUserId, CancellationToken ct = default);
}

/// <summary>
/// Roles and permissions for admin-ui, stored in auth-service (finding #20, phase 4b): the
/// permission names are the ones tokens carry. auth-service enforces the rules (system roles,
/// roles in use, unknown permissions); admin-service keeps its own audit log and refuses to add
/// permissions the caller does not hold (<see cref="GrantGuard"/>).
/// </summary>
public class RoleService(
    IAuthServiceClient authService,
    GrantGuard grantGuard,
    IAuditService auditService,
    ILogger<RoleService> logger) : IRoleService
{
    public async Task<Result<IReadOnlyList<RoleDto>>> GetRolesAsync(CancellationToken ct = default)
    {
        var result = await authService.GetRolesAsync(ct);
        return result.IsSuccess
            ? Result<IReadOnlyList<RoleDto>>.Success(result.Value!.OrderBy(r => r.Name).Select(ToDto).ToList().AsReadOnly())
            : Result<IReadOnlyList<RoleDto>>.Failure(result.Error!, result.ErrorCode);
    }

    public async Task<Result<RoleDto>> GetRoleAsync(int roleId, CancellationToken ct = default) =>
        Map(await authService.GetRoleAsync(roleId, ct));

    public async Task<Result<IReadOnlyList<PermissionDto>>> GetPermissionsAsync(CancellationToken ct = default)
    {
        var result = await authService.GetPermissionsAsync(ct);
        return result.IsSuccess
            ? Result<IReadOnlyList<PermissionDto>>.Success(result.Value!
                .OrderBy(p => p.Category).ThenBy(p => p.Name).Select(ToDto).ToList().AsReadOnly())
            : Result<IReadOnlyList<PermissionDto>>.Failure(result.Error!, result.ErrorCode);
    }

    public async Task<Result<RoleDto>> CreateRoleAsync(
        CreateRoleRequest request, int createdByUserId, CancellationToken ct = default)
    {
        var grant = await grantGuard.CheckPermissionGrantAsync(request.PermissionIds, [], ct);
        if (!grant.IsSuccess)
            return Result<RoleDto>.Failure(grant.Error!, grant.ErrorCode);

        var result = await authService.CreateRoleAsync(
            new AuthCreateRole(request.Name, request.Description, request.PermissionIds), ct);
        if (!result.IsSuccess)
            return Map(result);

        var role = result.Value!;
        await auditService.LogAppliedAsync(logger, createdByUserId, "role.create", "Role", role.Id.ToString(),
            newValues: JsonSerializer.Serialize(new { role.Name, Permissions = role.Permissions.Select(p => p.Name) }), ct: ct);
        logger.LogInformation("Role {RoleName} created by user {UserId}", role.Name, createdByUserId);
        return Map(result);
    }

    public async Task<Result<RoleDto>> UpdateRoleAsync(
        int roleId, UpdateRoleRequest request, int updatedByUserId, CancellationToken ct = default)
    {
        var before = await authService.GetRoleAsync(roleId, ct);
        if (!before.IsSuccess)
            return Map(before);

        var grant = await grantGuard.CheckPermissionGrantAsync(
            request.PermissionIds, before.Value!.Permissions.Select(p => p.Id).ToList(), ct);
        if (!grant.IsSuccess)
            return Result<RoleDto>.Failure(grant.Error!, grant.ErrorCode);

        var result = await authService.UpdateRoleAsync(
            roleId, new AuthUpdateRole(request.Description, request.IsActive, request.PermissionIds), ct);
        if (!result.IsSuccess)
            return Map(result);

        await auditService.LogAppliedAsync(logger, updatedByUserId, "role.update", "Role", roleId.ToString(),
            oldValues: JsonSerializer.Serialize(new { before.Value.IsActive, Permissions = before.Value.Permissions.Select(p => p.Name) }),
            newValues: JsonSerializer.Serialize(new { result.Value!.IsActive, Permissions = result.Value.Permissions.Select(p => p.Name) }),
            ct: ct);
        return Map(result);
    }

    public async Task<Result<bool>> DeleteRoleAsync(int roleId, int deletedByUserId, CancellationToken ct = default)
    {
        var role = await authService.GetRoleAsync(roleId, ct);
        if (!role.IsSuccess)
            return Result<bool>.Failure(role.Error!, role.ErrorCode);

        var result = await authService.DeleteRoleAsync(roleId, ct);
        if (result.IsSuccess)
            await auditService.LogAppliedAsync(logger, deletedByUserId, "role.delete", "Role", roleId.ToString(),
                oldValues: JsonSerializer.Serialize(new { role.Value!.Name }), ct: ct);
        return result;
    }

    private static Result<RoleDto> Map(Result<AuthRole> result) =>
        result.IsSuccess
            ? Result<RoleDto>.Success(ToDto(result.Value!))
            : Result<RoleDto>.Failure(result.Error!, result.ErrorCode);

    internal static RoleDto ToDto(AuthRole role) =>
        new(role.Id, role.Name, role.Description ?? string.Empty, role.IsActive, role.IsSystemRole,
            role.Permissions.OrderBy(p => p.Category).ThenBy(p => p.Name).Select(ToDto).ToList().AsReadOnly(),
            role.UserCount);

    private static PermissionDto ToDto(AuthPermission permission) =>
        new(permission.Id, permission.Name, permission.Category, permission.Description ?? string.Empty);
}
