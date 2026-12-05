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
        CreateUserRequest request, CogPrincipal caller, CancellationToken ct)
    {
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
            UserType       = request.UserType,
            DomainEntityId = request.DomainEntityId,
            MaxLevel       = request.MaxLevel,
            CreatedBy      = caller.AuditName,
            IsActive       = true
        };

        foreach (var role in requestedRoles)
            user.UserRoles.Add(new UserRole { RoleId = role.Id, AssignedBy = caller.AuditName });

        db.Users.Add(user);
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Created user {LoginName} (ID {UserId}) with roles [{Roles}] by {Caller}",
            user.LoginName, user.Id, string.Join(", ", requestedRoles.Select(r => r.Name)), caller.AuditName);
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

    public async Task<PagedResult<UserInfoResponse>> GetUsersAsync(int page, int pageSize, CancellationToken ct)
    {
        var paging = PageRequest.Normalize(page, pageSize);
        (page, pageSize) = (paging.Page, paging.PageSize);

        var query = db.Users
            .Include(u => u.UserRoles).ThenInclude(ur => ur.Role)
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

    public async Task<Result> RemoveRoleAsync(int userId, int roleId, CancellationToken ct)
    {
        var userRole = await db.UserRoles
            .FirstOrDefaultAsync(ur => ur.UserId == userId && ur.RoleId == roleId, ct);

        if (userRole is null) return Result.Success();

        db.UserRoles.Remove(userRole);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result> DeactivateUserAsync(int userId, CancellationToken ct)
    {
        var user = await db.Users.FindAsync([userId], ct);
        if (user is null) return Result.Failure("User not found", "NOT_FOUND");

        user.IsActive = false;

        // Revoke all active refresh tokens
        var tokens = await db.RefreshTokens
            .Where(rt => rt.UserId == userId && !rt.IsRevoked)
            .ToListAsync(ct);
        foreach (var token in tokens)
        {
            token.IsRevoked     = true;
            token.RevokedReason = "Account deactivated";
        }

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
        var activeTokens = await db.RefreshTokens
            .Where(rt => rt.UserId == userId && !rt.IsRevoked)
            .ToListAsync(ct);
        foreach (var token in activeTokens)
        {
            token.IsRevoked     = true;
            token.RevokedReason = "Password changed";
        }

        await db.SaveChangesAsync(ct);
        logger.LogInformation("Password changed for user {UserId}; {Count} refresh token(s) revoked", userId, activeTokens.Count);
        return Result.Success();
    }

    private static UserInfoResponse MapToResponse(ApplicationUser user) => new()
    {
        Id             = user.Id,
        LoginName      = user.LoginName,
        Email          = user.Email,
        UserType       = user.UserType.ToString(),
        DomainEntityId = user.DomainEntityId,
        IsActive       = user.IsActive,
        MaxLevel       = user.MaxLevel,
        Roles          = user.UserRoles.Select(ur => ur.Role.Name).ToList(),
        Permissions    = user.UserRoles
            .SelectMany(ur => ur.Role.RolePermissions)
            .Select(rp => rp.Permission.Name)
            .Distinct()
            .ToList()
    };
}
