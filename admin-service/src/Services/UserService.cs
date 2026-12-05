using System.Text.Json;
using AdminService.Common;
using AdminService.Models;
using AdminService.Services.AuthService;

namespace AdminService.Services;

public interface IUserService
{
    Task<Result<UserPagedResult>> GetUsersAsync(int page, int pageSize, string? search, CancellationToken ct = default);
    Task<Result<UserDto>> GetUserAsync(int userId, CancellationToken ct = default);
    Task<Result<UserDto>> CreateUserAsync(CreateUserRequest request, int createdByUserId, CancellationToken ct = default);
    Task<Result<UserDto>> UpdateUserAsync(int userId, UpdateUserRequest request, int updatedByUserId, CancellationToken ct = default);
    Task<Result<bool>> ResetPasswordAsync(int userId, ResetPasswordRequest request, int resetByUserId, CancellationToken ct = default);
    Task<Result<bool>> DeleteUserAsync(int userId, int deletedByUserId, CancellationToken ct = default);
    Task<Result<bool>> AssignRolesAsync(int userId, AssignRoleRequest request, int assignedByUserId, CancellationToken ct = default);
}

/// <summary>
/// Staff users for admin-ui, stored in auth-service (finding #20, phase 4b). Ids, roles and
/// role ids are auth-service's. admin-service only translates the shape
/// (<c>username</c> ↔ <c>loginName</c>, <c>maxAccessLevel</c> ↔ <c>maxLevel</c>) and keeps its own
/// audit log; auth-service enforces the rules (unique login, last administrator, ...).
/// </summary>
public class UserService(
    IAuthServiceClient authService,
    IAuditService auditService,
    ILogger<UserService> logger) : IUserService
{
    public async Task<Result<UserPagedResult>> GetUsersAsync(
        int page, int pageSize, string? search, CancellationToken ct = default)
    {
        var result = await authService.GetStaffUsersAsync(page, pageSize, search, ct);
        if (!result.IsSuccess)
            return Result<UserPagedResult>.Failure(result.Error!, result.ErrorCode);

        var users = result.Value!;
        var totalPages = users.PageSize == 0 ? 0 : (int)Math.Ceiling(users.TotalCount / (double)users.PageSize);
        return Result<UserPagedResult>.Success(new UserPagedResult(
            users.Items.Select(ToDto).ToList().AsReadOnly(),
            users.TotalCount, users.Page, users.PageSize, totalPages,
            users.Page < totalPages, users.Page > 1));
    }

    public async Task<Result<UserDto>> GetUserAsync(int userId, CancellationToken ct = default) =>
        Map(await authService.GetUserAsync(userId, ct));

    public async Task<Result<UserDto>> CreateUserAsync(
        CreateUserRequest request, int createdByUserId, CancellationToken ct = default)
    {
        var result = await authService.CreateUserAsync(new AuthCreateUser(
            request.Username, request.Password, request.Email, request.FirstName, request.LastName,
            request.MaxAccessLevel, request.RoleIds), ct);
        if (!result.IsSuccess)
            return Map(result);

        var user = result.Value!;
        await auditService.LogAsync(createdByUserId, "user.create", "User", user.Id.ToString(),
            newValues: JsonSerializer.Serialize(new { user.LoginName, user.Email, user.Roles }), ct: ct);
        logger.LogInformation("Staff user {LoginName} ({UserId}) created by user {CreatedBy}",
            user.LoginName, user.Id, createdByUserId);
        return Map(result);
    }

    public async Task<Result<UserDto>> UpdateUserAsync(
        int userId, UpdateUserRequest request, int updatedByUserId, CancellationToken ct = default)
    {
        var before = await authService.GetUserAsync(userId, ct);
        if (!before.IsSuccess)
            return Map(before);

        var result = await authService.UpdateUserAsync(userId, new AuthUpdateUser(
            request.Email, request.FirstName, request.LastName, request.MaxAccessLevel,
            request.IsActive, request.RoleIds), ct);
        if (!result.IsSuccess)
            return Map(result);

        await auditService.LogAsync(updatedByUserId, "user.update", "User", userId.ToString(),
            oldValues: JsonSerializer.Serialize(new { before.Value!.Email, before.Value.IsActive, before.Value.Roles }),
            newValues: JsonSerializer.Serialize(new { result.Value!.Email, result.Value.IsActive, result.Value.Roles }),
            ct: ct);
        return Map(result);
    }

    public async Task<Result<bool>> ResetPasswordAsync(
        int userId, ResetPasswordRequest request, int resetByUserId, CancellationToken ct = default)
    {
        var result = await authService.ResetPasswordAsync(userId, request.NewPassword, ct);
        if (result.IsSuccess)
            await auditService.LogAsync(resetByUserId, "user.password_reset", "User", userId.ToString(), ct: ct);
        return result;
    }

    /// <summary>Deactivates: auth-service keeps the user for the audit trail.</summary>
    public async Task<Result<bool>> DeleteUserAsync(int userId, int deletedByUserId, CancellationToken ct = default)
    {
        var result = await authService.DeactivateUserAsync(userId, ct);
        if (result.IsSuccess)
        {
            await auditService.LogAsync(deletedByUserId, "user.delete", "User", userId.ToString(), ct: ct);
            logger.LogInformation("User {UserId} deactivated by {DeletedBy}", userId, deletedByUserId);
        }
        return result;
    }

    /// <summary>
    /// Replaces the user's roles. auth-service's update replaces the whole profile, so the
    /// current profile is read first and sent back unchanged with the new role list.
    /// </summary>
    public async Task<Result<bool>> AssignRolesAsync(
        int userId, AssignRoleRequest request, int assignedByUserId, CancellationToken ct = default)
    {
        var current = await authService.GetUserAsync(userId, ct);
        if (!current.IsSuccess)
            return Result<bool>.Failure(current.Error!, current.ErrorCode);

        var user = current.Value!;
        var result = await authService.UpdateUserAsync(userId, new AuthUpdateUser(
            user.Email, user.FirstName, user.LastName, user.MaxLevel, user.IsActive, request.RoleIds), ct);
        if (!result.IsSuccess)
            return Result<bool>.Failure(result.Error!, result.ErrorCode);

        await auditService.LogAsync(assignedByUserId, "user.roles", "User", userId.ToString(),
            oldValues: JsonSerializer.Serialize(new { user.Roles }),
            newValues: JsonSerializer.Serialize(new { result.Value!.Roles }), ct: ct);
        return Result<bool>.Success(true);
    }

    private static Result<UserDto> Map(Result<AuthUser> result) =>
        result.IsSuccess
            ? Result<UserDto>.Success(ToDto(result.Value!))
            : Result<UserDto>.Failure(result.Error!, result.ErrorCode);

    internal static UserDto ToDto(AuthUser user) =>
        new(user.Id, user.LoginName, user.Email ?? string.Empty, user.FirstName ?? string.Empty,
            user.LastName ?? string.Empty, user.IsActive, user.MaxLevel ?? string.Empty,
            user.CreatedAt, user.LastLoginAt, user.Roles);
}
