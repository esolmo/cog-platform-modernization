using AuthService.Entities;
using AuthService.Models.Requests;
using AuthService.Models.Responses;
using Cog.Domain.Common;
using Cog.ServiceDefaults.Security;

namespace AuthService.Services;

public interface IUserService
{
    Task<Result<UserInfoResponse>> CreateUserAsync(CreateUserRequest request, CogPrincipal caller, CancellationToken ct, string? auditName = null);
    Task<Result<UserInfoResponse>> GetUserByIdAsync(int id, CancellationToken ct);
    Task<PagedResult<UserInfoResponse>> GetUsersAsync(int page, int pageSize, string? search, string? createdBy, CancellationToken ct, UserType? userType = null);
    Task<bool> WasCreatedByAsync(int userId, string createdBy, CancellationToken ct);
    Task<Result> AssignRoleAsync(int userId, int roleId, string assignedBy, CancellationToken ct);
    Task<Result> RemoveRoleAsync(int userId, int roleId, CancellationToken ct);
    Task<Result> DeactivateUserAsync(int userId, CancellationToken ct);
    Task<Result> ChangePasswordAsync(int userId, ChangePasswordRequest request, CancellationToken ct);
    Task<Result<UserInfoResponse>> UpdateUserAsync(int userId, UpdateUserRequest request, string updatedBy, CancellationToken ct);
    /// <summary>Replaces only the roles; the profile is read and kept inside the same lock as every update.</summary>
    Task<Result<UserInfoResponse>> SetRolesAsync(int userId, IReadOnlyList<int> roleIds, string updatedBy, CancellationToken ct);
    Task<Result> ResetPasswordAsync(int userId, ResetPasswordRequest request, string resetBy, CancellationToken ct);
}
