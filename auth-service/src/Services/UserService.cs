using AuthService.Data;
using AuthService.Entities;
using AuthService.Models.Requests;
using AuthService.Models.Responses;
using Cog.Domain.Common;
using Cog.ServiceDefaults.Http;
using Cog.ServiceDefaults.Security;
using Microsoft.EntityFrameworkCore;

namespace AuthService.Services;

public class UserService(AuthDbContext db, ILogger<UserService> logger) : IUserService
{
    /// <summary>
    /// Roles a MasterAgent may hand out. Anything else (Admin, LinesManager, MasterAgent, ...)
    /// can only be granted by an Admin or an internal service.
    /// </summary>
    public static readonly IReadOnlySet<string> RolesGrantableByMasterAgent =
        new HashSet<string>(StringComparer.Ordinal) { RoleNames.Agent, RoleNames.SubAgent, RoleNames.CustomerWeb };

    public async Task<Result<UserInfoResponse>> CreateUserAsync(
        CreateUserRequest request, CogPrincipal caller, CancellationToken ct, string? auditName = null)
    {
        // A service acting for a person (admin-service) passes "person via service".
        var createdBy = auditName ?? caller.AuditName;

        // Resolve every requested role up front; an unknown role is an error, not silently dropped.
        var requestedRoles = await db.Roles
            .Where(r => request.RoleIds.Contains(r.Id) || request.RoleNames.Contains(r.Name))
            .ToListAsync(ct);

        var unknownIds   = request.RoleIds.Except(requestedRoles.Select(r => r.Id)).ToList();
        var unknownNames = request.RoleNames.Except(requestedRoles.Select(r => r.Name), StringComparer.Ordinal).ToList();
        if (unknownIds.Count > 0 || unknownNames.Count > 0)
            return Result<UserInfoResponse>.Failure(
                $"Unknown role(s): {string.Join(", ", unknownIds.Select(i => i.ToString()).Concat(unknownNames))}",
                "ROLE_NOT_FOUND");

        var authorization = AuthorizeCreation(request, requestedRoles, caller);
        if (!authorization.IsSuccess)
        {
            logger.LogWarning("User creation by {Caller} denied: {Reason}", caller.AuditName, authorization.Error);
            return Result<UserInfoResponse>.Failure(authorization.Error!, authorization.ErrorCode!);
        }

        var exists = await db.Users.AnyAsync(u => u.LoginName == request.LoginName, ct);
        if (exists)
            return Result<UserInfoResponse>.Failure("Login name already in use", "DUPLICATE_LOGIN");

        var passwordHash = BCrypt.Net.BCrypt.HashPassword(request.Password, workFactor: 12);

        var user = new ApplicationUser
        {
            LoginName      = request.LoginName,
            PasswordHash   = passwordHash,
            Email          = request.Email,
            FirstName      = request.FirstName,
            LastName       = request.LastName,
            UserType       = request.UserType,
            DomainEntityId = request.DomainEntityId,
            MaxLevel       = request.MaxLevel,
            CreatedBy      = createdBy,
            IsActive       = true
        };

        foreach (var role in requestedRoles)
            user.UserRoles.Add(new UserRole { RoleId = role.Id, AssignedBy = createdBy });

        db.Users.Add(user);
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Created user {LoginName} (ID {UserId}) with roles [{Roles}] by {Caller}",
            user.LoginName, user.Id, string.Join(", ", requestedRoles.Select(r => r.Name)), createdBy);
        return await GetUserByIdAsync(user.Id, ct);
    }

    /// <summary>
    /// Admins and internal services may create any login. A MasterAgent may only create
    /// Agent/Customer logins with sub-roles, and may not link them to a domain entity:
    /// <c>DomainEntityId</c> decides which agent or customer the login acts as in every
    /// downstream service, so it is set only by accounts-service provisioning, which
    /// validates the hierarchy.
    /// </summary>
    internal static Result AuthorizeCreation(CreateUserRequest request, IReadOnlyCollection<Role> roles, CogPrincipal caller)
    {
        if (caller.HasUnrestrictedAccess)
            return Result.Success();

        if (!caller.IsInRole(RoleNames.MasterAgent))
            return Result.Failure("Only administrators and master agents can create users.", "FORBIDDEN");

        if (request.UserType == UserType.Employee)
            return Result.Failure("Master agents cannot create employee logins.", "FORBIDDEN");

        if (request.DomainEntityId.HasValue)
            return Result.Failure(
                "Master agents cannot link a login to an agent or customer record; " +
                "create the agent/customer through accounts-service instead.", "FORBIDDEN");

        var forbidden = roles.Select(r => r.Name).Where(n => !RolesGrantableByMasterAgent.Contains(n)).ToList();
        if (forbidden.Count > 0)
            return Result.Failure($"Master agents cannot grant role(s): {string.Join(", ", forbidden)}", "FORBIDDEN");

        return Result.Success();
    }

    public async Task<Result<UserInfoResponse>> GetUserByIdAsync(int id, CancellationToken ct)
    {
        var user = await db.Users
            .Include(u => u.UserRoles).ThenInclude(ur => ur.Role)
                .ThenInclude(r => r.RolePermissions).ThenInclude(rp => rp.Permission)
            .FirstOrDefaultAsync(u => u.Id == id, ct);

        if (user is null) return Result<UserInfoResponse>.Failure("User not found", "NOT_FOUND");

        return Result<UserInfoResponse>.Success(MapToResponse(user));
    }

    /// <param name="createdBy">When set, only users created by this login (a master agent's view).</param>
    public async Task<PagedResult<UserInfoResponse>> GetUsersAsync(
        int page, int pageSize, string? search, string? createdBy, CancellationToken ct, UserType? userType = null)
    {
        var paging = PageRequest.Normalize(page, pageSize);
        (page, pageSize) = (paging.Page, paging.PageSize);

        IQueryable<ApplicationUser> users = db.Users;
        if (createdBy is not null)
            users = users.Where(u => u.CreatedBy == createdBy);
        if (userType is not null)
            users = users.Where(u => u.UserType == userType);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            users = users.Where(u =>
                u.LoginName.Contains(term) ||
                (u.Email != null && u.Email.Contains(term)) ||
                (u.FirstName != null && u.FirstName.Contains(term)) ||
                (u.LastName != null && u.LastName.Contains(term)));
        }

        var query = users
            .Include(u => u.UserRoles).ThenInclude(ur => ur.Role)
                .ThenInclude(r => r.RolePermissions).ThenInclude(rp => rp.Permission)
            .AsSplitQuery()
            .OrderBy(u => u.LoginName);

        var total = await query.CountAsync(ct);
        var items = await query.Skip(paging.Skip).Take(paging.PageSize).ToListAsync(ct);

        return new PagedResult<UserInfoResponse>
        {
            Items      = items.Select(MapToResponse).ToList(),
            TotalCount = total,
            Page       = page,
            PageSize   = pageSize
        };
    }

    public Task<bool> WasCreatedByAsync(int userId, string createdBy, CancellationToken ct) =>
        db.Users.AnyAsync(u => u.Id == userId && u.CreatedBy == createdBy, ct);

    public async Task<Result> AssignRoleAsync(int userId, int roleId, string assignedBy, CancellationToken ct)
    {
        var user = await db.Users.FindAsync([userId], ct);
        if (user is null) return Result.Failure("User not found", "NOT_FOUND");

        var roleExists = await db.Roles.AnyAsync(r => r.Id == roleId, ct);
        if (!roleExists) return Result.Failure("Role not found", "ROLE_NOT_FOUND");

        var alreadyAssigned = await db.UserRoles
            .AnyAsync(ur => ur.UserId == userId && ur.RoleId == roleId, ct);

        if (alreadyAssigned) return Result.Success();

        db.UserRoles.Add(new UserRole { UserId = userId, RoleId = roleId, AssignedBy = assignedBy });
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public Task<Result> RemoveRoleAsync(int userId, int roleId, CancellationToken ct) =>
        WithAdminMembershipLockAsync(() => RemoveRoleCoreAsync(userId, roleId, ct), ct);

    public Task<Result> DeactivateUserAsync(int userId, CancellationToken ct) =>
        WithAdminMembershipLockAsync(() => DeactivateUserCoreAsync(userId, ct), ct);

    public Task<Result<UserInfoResponse>> UpdateUserAsync(
        int userId, UpdateUserRequest request, string updatedBy, CancellationToken ct) =>
        WithAdminMembershipLockAsync(() => UpdateUserCoreAsync(userId, request, updatedBy, ct), ct);

    public Task<Result<UserInfoResponse>> SetRolesAsync(
        int userId, IReadOnlyList<int> roleIds, string updatedBy, CancellationToken ct) =>
        WithAdminMembershipLockAsync(async () =>
        {
            // Every update takes this lock, so the profile read here cannot be stale when written back.
            var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
            if (user is null) return Result<UserInfoResponse>.Failure("User not found", "NOT_FOUND");

            return await UpdateUserCoreAsync(userId, new UpdateUserRequest
            {
                Email = user.Email, FirstName = user.FirstName, LastName = user.LastName,
                MaxLevel = user.MaxLevel, IsActive = user.IsActive, RoleIds = [.. roleIds]
            }, updatedBy, ct);
        }, ct);

    private async Task<Result> RemoveRoleCoreAsync(int userId, int roleId, CancellationToken ct)
    {
        var userRole = await db.UserRoles
            .Include(ur => ur.Role)
            .FirstOrDefaultAsync(ur => ur.UserId == userId && ur.RoleId == roleId, ct);

        if (userRole is null) return Result.Success();

        if (userRole.Role.Name == RoleNames.Admin && await IsLastActiveAdminAsync(userId, ct))
            return LastAdminFailure();

        db.UserRoles.Remove(userRole);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    private async Task<Result> DeactivateUserCoreAsync(int userId, CancellationToken ct)
    {
        var user = await db.Users.FindAsync([userId], ct);
        if (user is null) return Result.Failure("User not found", "NOT_FOUND");

        if (await IsLastActiveAdminAsync(userId, ct))
            return LastAdminFailure();

        user.IsActive = false;
        await RevokeRefreshTokensAsync(userId, "Account deactivated", ct);

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result> ChangePasswordAsync(int userId, ChangePasswordRequest request, CancellationToken ct)
    {
        var user = await db.Users.FindAsync([userId], ct);
        if (user is null) return Result.Failure("User not found", "NOT_FOUND");

        if (!BCrypt.Net.BCrypt.Verify(request.CurrentPassword, user.PasswordHash))
            return Result.Failure("Current password is incorrect", "INVALID_PASSWORD");

        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword, workFactor: 12);

        // A password change must end every other session: revoke all refresh tokens so a
        // stolen token cannot outlive the change (access tokens expire within minutes).
        var revoked = await RevokeRefreshTokensAsync(userId, "Password changed", ct);

        await db.SaveChangesAsync(ct);
        logger.LogInformation("Password changed for user {UserId}; {Count} refresh token(s) revoked", userId, revoked);
        return Result.Success();
    }

    private async Task<Result<UserInfoResponse>> UpdateUserCoreAsync(
        int userId, UpdateUserRequest request, string updatedBy, CancellationToken ct)
    {
        var user = await db.Users
            .Include(u => u.UserRoles).ThenInclude(ur => ur.Role)
            .FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null) return Result<UserInfoResponse>.Failure("User not found", "NOT_FOUND");

        List<Role>? newRoles = null;
        if (request.RoleIds is not null)
        {
            var roleIds = request.RoleIds.Distinct().ToList();
            newRoles = await db.Roles.Where(r => roleIds.Contains(r.Id)).ToListAsync(ct);
            var unknown = roleIds.Except(newRoles.Select(r => r.Id)).ToList();
            if (unknown.Count > 0)
                return Result<UserInfoResponse>.Failure(
                    $"Unknown role(s): {string.Join(", ", unknown)}", "ROLE_NOT_FOUND");
        }

        var rolesAfter = newRoles ?? user.UserRoles.Select(ur => ur.Role).ToList();
        // The validator requires IsActive; called directly, a missing value keeps the current one.
        var isActive = request.IsActive ?? user.IsActive;
        var staysAdmin = isActive && rolesAfter.Any(r => r.Name == RoleNames.Admin && r.IsActive);
        if (!staysAdmin && await IsLastActiveAdminAsync(userId, ct))
            return Result<UserInfoResponse>.Failure(LastAdminFailure().Error!, "LAST_ADMIN");

        user.Email     = request.Email;
        user.FirstName = request.FirstName;
        user.LastName  = request.LastName;
        user.MaxLevel  = request.MaxLevel;

        if (newRoles is not null)
        {
            var newRoleIds = newRoles.Select(r => r.Id).ToHashSet();
            foreach (var removed in user.UserRoles.Where(ur => !newRoleIds.Contains(ur.RoleId)).ToList())
                user.UserRoles.Remove(removed);

            var currentRoleIds = user.UserRoles.Select(ur => ur.RoleId).ToHashSet();
            foreach (var added in newRoles.Where(r => !currentRoleIds.Contains(r.Id)))
                user.UserRoles.Add(new UserRole { UserId = userId, RoleId = added.Id, AssignedBy = updatedBy });
        }

        var deactivating = user.IsActive && !isActive;
        user.IsActive = isActive;
        if (deactivating)
            await RevokeRefreshTokensAsync(userId, "Account deactivated", ct);

        await db.SaveChangesAsync(ct);

        // Role changes reach the user at their next login or token refresh: refresh rebuilds
        // the claims from the database, and access tokens live only minutes.
        logger.LogInformation(
            "User {UserId} updated by {UpdatedBy}: active={IsActive}, roles={Roles}",
            userId, updatedBy, user.IsActive,
            newRoles is null ? "(unchanged)" : string.Join(", ", newRoles.Select(r => r.Name)));
        return await GetUserByIdAsync(userId, ct);
    }

    public async Task<Result> ResetPasswordAsync(
        int userId, ResetPasswordRequest request, string resetBy, CancellationToken ct)
    {
        var user = await db.Users.FindAsync([userId], ct);
        if (user is null) return Result.Failure("User not found", "NOT_FOUND");

        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword, workFactor: 12);
        var revoked = await RevokeRefreshTokensAsync(userId, "Password reset by administrator", ct);

        await db.SaveChangesAsync(ct);
        logger.LogInformation(
            "Password for user {UserId} reset by {ResetBy}; {Count} refresh token(s) revoked", userId, resetBy, revoked);
        return Result.Success();
    }

    /// <summary>
    /// True when <paramref name="userId"/> is the only active user holding the active Admin role.
    /// Removing that user's admin access would leave nobody able to manage users.
    /// </summary>
    private async Task<bool> IsLastActiveAdminAsync(int userId, CancellationToken ct)
    {
        var activeAdmins = db.UserRoles.Where(ur =>
            ur.User.IsActive && ur.Role.IsActive && ur.Role.Name == RoleNames.Admin);

        return await activeAdmins.AnyAsync(ur => ur.UserId == userId, ct)
            && !await activeAdmins.AnyAsync(ur => ur.UserId != userId, ct);
    }

    /// <summary>
    /// Runs a change that could remove an administrator under one exclusive application lock,
    /// inside a transaction. Without it, two administrators demoting each other at the same time
    /// would both pass the last-admin check and leave no active administrator. The lock is
    /// released when the transaction ends. (The in-memory test provider has no transactions or
    /// locks; there the action runs as is.)
    /// </summary>
    private async Task<T> WithAdminMembershipLockAsync<T>(Func<Task<T>> action, CancellationToken ct)
    {
        if (!db.Database.IsRelational())
            return await action();

        // Retry-on-failure is enabled, so a user transaction must run inside the execution strategy.
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();   // a retry starts from fresh data
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await db.Database.ExecuteSqlRawAsync(AcquireAdminMembershipLockSql, ct);
            var result = await action();
            await transaction.CommitAsync(ct);
            return result;
        });
    }

    internal const string AdminMembershipLockResource = "auth:admin-membership";

    private const string AcquireAdminMembershipLockSql = $"""
        DECLARE @status int;
        EXEC @status = sp_getapplock @Resource = N'{AdminMembershipLockResource}', @LockMode = 'Exclusive',
                                     @LockOwner = 'Transaction', @LockTimeout = 10000;
        IF @status < 0 THROW 50001, 'Timed out waiting for the admin-membership lock.', 1;
        """;

    private static Result LastAdminFailure() =>
        Result.Failure("This is the last active administrator; add another administrator first.", "LAST_ADMIN");

    /// <summary>Marks the user's refresh tokens revoked; the caller saves.</summary>
    private async Task<int> RevokeRefreshTokensAsync(int userId, string reason, CancellationToken ct)
    {
        var tokens = await db.RefreshTokens
            .Where(rt => rt.UserId == userId && !rt.IsRevoked)
            .ToListAsync(ct);
        foreach (var token in tokens)
        {
            token.IsRevoked     = true;
            token.RevokedReason = reason;
        }
        return tokens.Count;
    }

    private static UserInfoResponse MapToResponse(ApplicationUser user) => new()
    {
        Id             = user.Id,
        LoginName      = user.LoginName,
        Email          = user.Email,
        FirstName      = user.FirstName,
        LastName       = user.LastName,
        UserType       = user.UserType.ToString(),
        DomainEntityId = user.DomainEntityId,
        IsActive       = user.IsActive,
        MaxLevel       = user.MaxLevel,
        CreatedAt      = user.CreatedAt,
        LastLoginAt    = user.LastLoginAt,
        Roles          = EffectiveAccess.RoleNames(user),
        Permissions    = EffectiveAccess.PermissionNames(user)
    };
}
