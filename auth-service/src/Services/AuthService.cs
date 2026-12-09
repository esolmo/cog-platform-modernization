using AuthService.Configuration;
using AuthService.Data;
using AuthService.Entities;
using AuthService.Models.Requests;
using AuthService.Models.Responses;
using Cog.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AuthService.Services;

public class AuthService(
    AuthDbContext db,
    ITokenService tokenService,
    ILoginAttemptTracker loginAttempts,
    IOptions<JwtOptions> jwtOptions,
    ILogger<AuthService> logger) : IAuthService
{
    private readonly JwtOptions _jwt = jwtOptions.Value;

    // Verified against when the login name is unknown, so an unknown user costs the same
    // BCrypt work as a wrong password and response timing does not reveal valid logins.
    private static readonly Lazy<string> TimingEqualizerHash =
        new(() => BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString(), workFactor: 12));

    public async Task<Result<AuthTokenResponse>> LoginAsync(
        LoginRequest request, string? ipAddress, CancellationToken ct)
    {
        var user = await db.Users
            .Include(u => u.UserRoles).ThenInclude(ur => ur.Role)
                .ThenInclude(r => r.RolePermissions).ThenInclude(rp => rp.Permission)
            .FirstOrDefaultAsync(u => u.LoginName == request.LoginName, ct);

        if (await loginAttempts.IsLockedOutAsync(request.LoginName, ct))
        {
            logger.LogWarning("Login refused: {LoginName} is temporarily locked after repeated failures", request.LoginName);
            return Result<AuthTokenResponse>.Failure(
                "Too many failed attempts. Try again later.", "ACCOUNT_LOCKED");
        }

        // Always run exactly one BCrypt verification, whether or not the user exists.
        var passwordMatches = BCrypt.Net.BCrypt.Verify(request.Password, user?.PasswordHash ?? TimingEqualizerHash.Value);

        if (user is null || !user.IsActive || !passwordMatches)
        {
            await loginAttempts.RecordFailureAsync(request.LoginName, ct);
            logger.LogWarning("Login failed for {LoginName}: {Reason}", request.LoginName,
                user is null ? "unknown login" : !user.IsActive ? "inactive account" : "invalid password");
            return Result<AuthTokenResponse>.Failure("Invalid credentials", "INVALID_CREDENTIALS");
        }

        await loginAttempts.ResetAsync(request.LoginName, ct);

        var roles       = EffectiveAccess.RoleNames(user);
        var permissions = EffectiveAccess.PermissionNames(user);

        var accessToken  = tokenService.GenerateAccessToken(user, roles, permissions);
        var refreshToken = tokenService.GenerateRefreshToken();
        var tokenHash    = tokenService.HashToken(refreshToken);

        // Revoke previous active refresh tokens for this user (single-session policy per user)
        var existingTokens = await db.RefreshTokens
            .Where(rt => rt.UserId == user.Id && !rt.IsRevoked && rt.ExpiresAt > DateTime.UtcNow)
            .ToListAsync(ct);
        foreach (var existingToken in existingTokens)
        {
            existingToken.IsRevoked = true;
            existingToken.RevokedReason = "Replaced by new login";
        }

        db.RefreshTokens.Add(new RefreshToken
        {
            UserId       = user.Id,
            TokenHash    = tokenHash,
            ExpiresAt    = DateTime.UtcNow.AddDays(_jwt.RefreshTokenExpiryDays),
            CreatedByIp  = ipAddress
        });

        user.LastLoginAt = DateTime.UtcNow;
        if (LoginHistory.NormalizeIp(ipAddress) is { } loginIp)
            db.LoginRecords.Add(new LoginRecord
            {
                UserId = user.Id, UserType = user.UserType, DomainEntityId = user.DomainEntityId,
                IpAddress = loginIp, LoggedInAt = user.LastLoginAt.Value,
            });
        await db.SaveChangesAsync(ct);

        logger.LogInformation("User {LoginName} (ID {UserId}) logged in successfully", user.LoginName, user.Id);

        return Result<AuthTokenResponse>.Success(new AuthTokenResponse
        {
            AccessToken            = accessToken,
            RefreshToken           = refreshToken,
            AccessTokenExpiresAt   = DateTime.UtcNow.AddMinutes(_jwt.AccessTokenExpiryMinutes),
            RefreshTokenExpiresAt  = DateTime.UtcNow.AddDays(_jwt.RefreshTokenExpiryDays),
            UserId                 = user.Id,
            LoginName              = user.LoginName,
            UserType               = user.UserType.ToString(),
            DomainEntityId         = user.DomainEntityId,
            Roles                  = roles,
            Permissions            = permissions
        });
    }

    public async Task<Result<AuthTokenResponse>> RefreshAsync(
        string refreshToken, string? ipAddress, CancellationToken ct)
    {
        var tokenHash = tokenService.HashToken(refreshToken);

        var storedToken = await db.RefreshTokens
            .Include(rt => rt.User)
                .ThenInclude(u => u.UserRoles).ThenInclude(ur => ur.Role)
                    .ThenInclude(r => r.RolePermissions).ThenInclude(rp => rp.Permission)
            .FirstOrDefaultAsync(rt => rt.TokenHash == tokenHash, ct);

        if (storedToken is null)
            return Result<AuthTokenResponse>.Failure("Invalid refresh token", "INVALID_TOKEN");

        if (!storedToken.IsActive)
        {
            // Token reuse detected — revoke entire family
            if (storedToken.IsRevoked)
            {
                logger.LogWarning("Refresh token reuse detected for user {UserId} — revoking all tokens",
                    storedToken.UserId);
                await RevokeAllUserTokensAsync(storedToken.UserId, "Token reuse detected", ct);
            }
            return Result<AuthTokenResponse>.Failure("Refresh token is no longer valid", "TOKEN_EXPIRED");
        }

        var user        = storedToken.User;
        var roles       = EffectiveAccess.RoleNames(user);
        var permissions = EffectiveAccess.PermissionNames(user);

        var newAccessToken  = tokenService.GenerateAccessToken(user, roles, permissions);
        var newRefreshToken = tokenService.GenerateRefreshToken();
        var newTokenHash    = tokenService.HashToken(newRefreshToken);

        // Rotate: revoke old, issue new. IsRevoked is a concurrency token, so if two requests
        // race with the same refresh token only the first rotation commits; the loser is
        // treated as token reuse (the same response a replayed token gets).
        storedToken.IsRevoked = true;
        storedToken.RevokedReason = "Replaced by token rotation";
        storedToken.ReplacedByTokenHash = newTokenHash;

        db.RefreshTokens.Add(new RefreshToken
        {
            UserId      = user.Id,
            TokenHash   = newTokenHash,
            ExpiresAt   = DateTime.UtcNow.AddDays(_jwt.RefreshTokenExpiryDays),
            CreatedByIp = ipAddress
        });

        // A session kept alive by refreshes may move to another network: note the new address,
        // but only when it changed, so a refresh every few minutes does not add a row each time.
        if (LoginHistory.NormalizeIp(ipAddress) is { } refreshIp)
        {
            var lastIp = await db.LoginRecords.Where(r => r.UserId == user.Id)
                .OrderByDescending(r => r.LoggedInAt).ThenByDescending(r => r.Id)
                .Select(r => r.IpAddress).FirstOrDefaultAsync(ct);
            if (lastIp != refreshIp)
                db.LoginRecords.Add(new LoginRecord
                {
                    UserId = user.Id, UserType = user.UserType, DomainEntityId = user.DomainEntityId, IpAddress = refreshIp,
                });
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            logger.LogWarning("Concurrent refresh with the same token for user {UserId} — revoking all tokens", user.Id);
            await RevokeAllUserTokensAsync(user.Id, "Concurrent refresh token reuse", ct);
            return Result<AuthTokenResponse>.Failure("Refresh token is no longer valid", "TOKEN_EXPIRED");
        }

        return Result<AuthTokenResponse>.Success(new AuthTokenResponse
        {
            AccessToken           = newAccessToken,
            RefreshToken          = newRefreshToken,
            AccessTokenExpiresAt  = DateTime.UtcNow.AddMinutes(_jwt.AccessTokenExpiryMinutes),
            RefreshTokenExpiresAt = DateTime.UtcNow.AddDays(_jwt.RefreshTokenExpiryDays),
            UserId                = user.Id,
            LoginName             = user.LoginName,
            UserType              = user.UserType.ToString(),
            DomainEntityId        = user.DomainEntityId,
            Roles                 = roles,
            Permissions           = permissions
        });
    }

    public async Task<Result> LogoutAsync(string refreshToken, CancellationToken ct)
    {
        var tokenHash   = tokenService.HashToken(refreshToken);
        var storedToken = await db.RefreshTokens
            .FirstOrDefaultAsync(rt => rt.TokenHash == tokenHash, ct);

        if (storedToken is null || !storedToken.IsActive)
            return Result.Success(); // idempotent

        storedToken.IsRevoked     = true;
        storedToken.RevokedReason = "User logout";
        await db.SaveChangesAsync(ct);

        logger.LogInformation("User {UserId} logged out", storedToken.UserId);
        return Result.Success();
    }

    public async Task<Result<UserInfoResponse>> GetCurrentUserAsync(int userId, CancellationToken ct)
    {
        var user = await db.Users
            .Include(u => u.UserRoles).ThenInclude(ur => ur.Role)
                .ThenInclude(r => r.RolePermissions).ThenInclude(rp => rp.Permission)
            .FirstOrDefaultAsync(u => u.Id == userId, ct);

        if (user is null) return Result<UserInfoResponse>.Failure("User not found", "NOT_FOUND");

        return Result<UserInfoResponse>.Success(MapToUserInfo(user));
    }

    private async Task RevokeAllUserTokensAsync(int userId, string reason, CancellationToken ct)
    {
        var tokens = await db.RefreshTokens
            .Where(rt => rt.UserId == userId && !rt.IsRevoked)
            .ToListAsync(ct);

        foreach (var token in tokens)
        {
            token.IsRevoked     = true;
            token.RevokedReason = reason;
        }
        await db.SaveChangesAsync(ct);
    }

    private static UserInfoResponse MapToUserInfo(ApplicationUser user) => new()
    {
        Id             = user.Id,
        LoginName      = user.LoginName,
        Email          = user.Email,
        UserType       = user.UserType.ToString(),
        DomainEntityId = user.DomainEntityId,
        IsActive       = user.IsActive,
        MaxLevel       = user.MaxLevel,
        FirstName      = user.FirstName,
        LastName       = user.LastName,
        CreatedAt      = user.CreatedAt,
        LastLoginAt    = user.LastLoginAt,
        Roles          = EffectiveAccess.RoleNames(user),
        Permissions    = EffectiveAccess.PermissionNames(user)
    };
}
