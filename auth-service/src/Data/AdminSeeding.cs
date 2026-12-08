using AuthService.Entities;
using Microsoft.EntityFrameworkCore;

namespace AuthService.Data;

/// <summary>
/// How administrator logins come to exist. No migration or SQL script creates one any more.
/// <list type="bullet">
/// <item>Development start-up creates <c>admin</c> with the published password <c>Admin123!</c>
/// (the demo, local runs and the E2E suites sign in with it).</item>
/// <item>Start-up elsewhere deactivates an <c>admin</c> that still has that password (left by the
/// old <c>SeedAdminUser</c> migration or script), because anyone could sign in with it.</item>
/// <item>Start-up elsewhere creates the first administrator from <c>BootstrapAdmin:LoginName</c>
/// and <c>BootstrapAdmin:Password</c> when they are set and no active administrator exists.</item>
/// </list>
/// </summary>
public static class AdminSeeding
{
    public const string DevelopmentLoginName = "admin";
    public const string DevelopmentPassword = "Admin123!";
    public const int MinimumBootstrapPasswordLength = 12;

    /// <summary>
    /// Development: creates the <c>admin</c> login with the Admin role when there is none.
    /// An existing <c>admin</c> is left as it is (its password may have been changed).
    /// </summary>
    /// <returns>Whether the login was created.</returns>
    public static async Task<bool> EnsureDevelopmentAdminAsync(AuthDbContext db, ILogger logger, CancellationToken ct = default)
    {
        if (await db.Users.AnyAsync(u => u.LoginName == DevelopmentLoginName, ct))
            return false;

        var created = await CreateAdminAsync(db, DevelopmentLoginName, DevelopmentPassword, "development-seed", logger, ct);
        if (created)
            logger.LogWarning("Development: created the '{LoginName}' login with the published development password", DevelopmentLoginName);
        return created;
    }

    /// <summary>
    /// Outside Development: deactivates an active <c>admin</c> login whose password is still the
    /// published one, and ends its sessions. An <c>admin</c> whose password was changed is kept.
    /// </summary>
    /// <returns>Whether the login was deactivated.</returns>
    public static async Task<bool> RetirePublishedAdminAsync(AuthDbContext db, ILogger logger, CancellationToken ct = default)
    {
        var admin = await db.Users.SingleOrDefaultAsync(u => u.LoginName == DevelopmentLoginName && u.IsActive, ct);
        if (admin is null || !BCrypt.Net.BCrypt.Verify(DevelopmentPassword, admin.PasswordHash))
            return false;

        admin.IsActive = false;
        var sessions = await db.RefreshTokens.Where(t => t.UserId == admin.Id && !t.IsRevoked).ToListAsync(ct);
        foreach (var session in sessions)
        {
            session.IsRevoked = true;
            session.RevokedReason = "Published development password";
        }
        await db.SaveChangesAsync(ct);

        logger.LogWarning(
            "Deactivated the '{LoginName}' login: it still had the published development password. " +
            "Set BootstrapAdmin:LoginName and BootstrapAdmin:Password to create a first administrator if there is none",
            DevelopmentLoginName);
        return true;
    }

    /// <summary>
    /// Outside Development: creates the first administrator from configuration, only while no
    /// active user holds the Admin role. The password must be at least
    /// <see cref="MinimumBootstrapPasswordLength"/> characters and not the published one.
    /// </summary>
    /// <returns>Whether the login was created.</returns>
    public static async Task<bool> BootstrapAdminAsync(
        AuthDbContext db, string? loginName, string? password, ILogger logger, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(loginName) || string.IsNullOrEmpty(password))
            return false;

        if (await db.UserRoles.AnyAsync(ur => ur.Role.Name == RoleNames.Admin && ur.User.IsActive, ct))
            return false;

        loginName = loginName.Trim();
        if (password.Length < MinimumBootstrapPasswordLength || password == DevelopmentPassword)
        {
            logger.LogError(
                "Bootstrap administrator not created: BootstrapAdmin:Password must be at least {Length} characters and not the published development password",
                MinimumBootstrapPasswordLength);
            return false;
        }
        if (await db.Users.AnyAsync(u => u.LoginName == loginName, ct))
        {
            logger.LogError("Bootstrap administrator not created: the login name '{LoginName}' is already taken", loginName);
            return false;
        }

        var created = await CreateAdminAsync(db, loginName, password, "bootstrap", logger, ct);
        if (created)
            logger.LogWarning(
                "Created the bootstrap administrator '{LoginName}'. Remove BootstrapAdmin:Password from the configuration now",
                loginName);
        return created;
    }

    private static async Task<bool> CreateAdminAsync(
        AuthDbContext db, string loginName, string password, string createdBy, ILogger logger, CancellationToken ct)
    {
        var adminRole = await db.Roles.SingleOrDefaultAsync(r => r.Name == RoleNames.Admin, ct);
        if (adminRole is null)
        {
            logger.LogWarning("Administrator '{LoginName}' not created: there is no {Role} role (are the migrations applied?)", loginName, RoleNames.Admin);
            return false;
        }

        var admin = new ApplicationUser
        {
            LoginName = loginName,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(password, workFactor: 12),
            UserType = UserType.Employee,
            MaxLevel = "Admin",
            CreatedBy = createdBy,
        };
        admin.UserRoles.Add(new UserRole { Role = adminRole, AssignedBy = createdBy });
        db.Users.Add(admin);

        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException)
        {
            // Two instances started together and the other one won the unique login name.
            foreach (var entry in db.ChangeTracker.Entries().ToList())
                entry.State = EntityState.Detached;
            if (await db.Users.AnyAsync(u => u.LoginName == loginName, ct))
                return false;
            throw;
        }
    }
}
