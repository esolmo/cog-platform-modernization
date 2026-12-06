using AuthService.Data;
using AuthService.Entities;
using AuthService.Models.Requests;
using AuthService.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AuthService.Tests.Unit;

/// <summary>Update, admin password reset, search and the last-administrator guard.</summary>
public class UserManagementTests : IDisposable
{
    private const int AgentRoleId = 1, AdminRoleId = 2, ReportsRoleId = 3, RetiredRoleId = 4;

    private readonly AuthDbContext _db;
    private readonly UserService   _sut;

    public UserManagementTests()
    {
        _db = new AuthDbContext(new DbContextOptionsBuilder<AuthDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _sut = new UserService(_db, NullLogger<UserService>.Instance);

        var reportsView = new Permission { Id = 1, Name = PermissionNames.ReportsView, Category = "Reports" };
        var linesWrite  = new Permission { Id = 2, Name = PermissionNames.LinesWrite,  Category = "Lines" };
        _db.Permissions.AddRange(reportsView, linesWrite);
        _db.Roles.AddRange(
            new Role { Id = AgentRoleId,   Name = RoleNames.Agent, IsSystemRole = true },
            new Role { Id = AdminRoleId,   Name = RoleNames.Admin, IsSystemRole = true },
            new Role { Id = ReportsRoleId, Name = RoleNames.ReportsViewer,
                       RolePermissions = { new RolePermission { PermissionId = reportsView.Id } } },
            new Role { Id = RetiredRoleId, Name = "Retired", IsActive = false,
                       RolePermissions = { new RolePermission { PermissionId = linesWrite.Id } } });
        _db.SaveChanges();
    }

    public void Dispose() => _db.Dispose();

    private ApplicationUser SeedUser(string login, bool isActive = true, params int[] roleIds)
    {
        var user = new ApplicationUser
        {
            LoginName = login, PasswordHash = BCrypt.Net.BCrypt.HashPassword("OldPass123", 4),
            UserType = UserType.Employee, IsActive = isActive
        };
        foreach (var roleId in roleIds) user.UserRoles.Add(new UserRole { RoleId = roleId });
        _db.Users.Add(user);
        _db.SaveChanges();
        return user;
    }

    private void SeedActiveRefreshToken(int userId)
    {
        _db.RefreshTokens.Add(new RefreshToken
        {
            UserId = userId, TokenHash = Guid.NewGuid().ToString("N"), ExpiresAt = DateTime.UtcNow.AddDays(1)
        });
        _db.SaveChanges();
    }

    // ── Update ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Update_changes_profile_and_replaces_roles()
    {
        SeedUser("admin2", true, AdminRoleId);
        var user = SeedUser("bob", true, AgentRoleId);

        var result = await _sut.UpdateUserAsync(user.Id, new UpdateUserRequest
        {
            Email = "bob@example.com", FirstName = "Bob", LastName = "Smith", MaxLevel = "Senior",
            IsActive = true, RoleIds = [ReportsRoleId]
        }, "alice via admin-service", CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.FirstName.Should().Be("Bob");
        result.Value.Email.Should().Be("bob@example.com");
        result.Value.Roles.Should().Equal(RoleNames.ReportsViewer);
        result.Value.Permissions.Should().Equal(PermissionNames.ReportsView);
        _db.UserRoles.Single(ur => ur.UserId == user.Id).AssignedBy.Should().Be("alice via admin-service");
    }

    [Fact]
    public async Task Update_without_role_ids_keeps_roles()
    {
        var user = SeedUser("bob", true, AgentRoleId);

        var result = await _sut.UpdateUserAsync(user.Id,
            new UpdateUserRequest { FirstName = "Bob", IsActive = true, RoleIds = null }, "alice", CancellationToken.None);

        result.Value!.Roles.Should().Equal(RoleNames.Agent);
    }

    [Fact]
    public async Task Update_with_unknown_role_fails_and_changes_nothing()
    {
        var user = SeedUser("bob", true, AgentRoleId);

        var result = await _sut.UpdateUserAsync(user.Id,
            new UpdateUserRequest { FirstName = "Changed", IsActive = true, RoleIds = [999] }, "alice", CancellationToken.None);

        result.ErrorCode.Should().Be("ROLE_NOT_FOUND");
        (await _db.Users.AsNoTracking().SingleAsync(u => u.Id == user.Id)).FirstName.Should().BeNull();
    }

    [Fact]
    public async Task Update_deactivating_revokes_refresh_tokens()
    {
        var user = SeedUser("bob", true, AgentRoleId);
        SeedActiveRefreshToken(user.Id);

        var result = await _sut.UpdateUserAsync(user.Id, new UpdateUserRequest { IsActive = false }, "alice", CancellationToken.None);

        result.Value!.IsActive.Should().BeFalse();
        _db.RefreshTokens.Should().OnlyContain(t => t.IsRevoked && t.RevokedReason == "Account deactivated");
    }

    [Fact]
    public async Task Update_unknown_user_is_not_found() =>
        (await _sut.UpdateUserAsync(404, new UpdateUserRequest(), "alice", CancellationToken.None))
            .ErrorCode.Should().Be("NOT_FOUND");

    // ── Last administrator guard ──────────────────────────────────────────────

    [Fact]
    public async Task Removing_admin_role_from_last_admin_is_refused()
    {
        var admin = SeedUser("onlyadmin", true, AdminRoleId);

        var result = await _sut.UpdateUserAsync(admin.Id,
            new UpdateUserRequest { IsActive = true, RoleIds = [AgentRoleId] }, "onlyadmin", CancellationToken.None);

        result.ErrorCode.Should().Be("LAST_ADMIN");
        _db.UserRoles.Should().ContainSingle(ur => ur.UserId == admin.Id && ur.RoleId == AdminRoleId);
    }

    [Fact]
    public async Task Deactivating_last_admin_is_refused_by_update_and_delete()
    {
        var admin = SeedUser("onlyadmin", true, AdminRoleId);

        (await _sut.UpdateUserAsync(admin.Id, new UpdateUserRequest { IsActive = false }, "x", CancellationToken.None))
            .ErrorCode.Should().Be("LAST_ADMIN");
        (await _sut.DeactivateUserAsync(admin.Id, CancellationToken.None)).ErrorCode.Should().Be("LAST_ADMIN");
        (await _sut.RemoveRoleAsync(admin.Id, AdminRoleId, CancellationToken.None)).ErrorCode.Should().Be("LAST_ADMIN");
    }

    [Fact]
    public async Task Inactive_other_admin_does_not_count()
    {
        var admin = SeedUser("onlyadmin", true, AdminRoleId);
        SeedUser("formeradmin", isActive: false, AdminRoleId);

        (await _sut.DeactivateUserAsync(admin.Id, CancellationToken.None)).ErrorCode.Should().Be("LAST_ADMIN");
    }

    [Fact]
    public async Task Admin_can_be_demoted_when_another_active_admin_exists()
    {
        var admin = SeedUser("admin1", true, AdminRoleId);
        SeedUser("admin2", true, AdminRoleId);

        (await _sut.RemoveRoleAsync(admin.Id, AdminRoleId, CancellationToken.None)).IsSuccess.Should().BeTrue();
    }

    // ── Reset password ────────────────────────────────────────────────────────

    [Fact]
    public async Task Reset_password_sets_new_hash_and_revokes_sessions()
    {
        var user = SeedUser("bob", true, AgentRoleId);
        SeedActiveRefreshToken(user.Id);

        var result = await _sut.ResetPasswordAsync(user.Id, new ResetPasswordRequest { NewPassword = "NewPass123" },
            "alice", CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        var stored = await _db.Users.AsNoTracking().SingleAsync(u => u.Id == user.Id);
        BCrypt.Net.BCrypt.Verify("NewPass123", stored.PasswordHash).Should().BeTrue();
        _db.RefreshTokens.Should().OnlyContain(t => t.IsRevoked);
    }

    [Fact]
    public async Task Reset_password_for_unknown_user_is_not_found() =>
        (await _sut.ResetPasswordAsync(404, new ResetPasswordRequest { NewPassword = "NewPass123" }, "a", CancellationToken.None))
            .ErrorCode.Should().Be("NOT_FOUND");

    [Theory]
    [InlineData("short1A")]
    [InlineData("nouppercase1")]
    [InlineData("NoDigitsHere")]
    public void Reset_password_request_enforces_password_policy(string password) =>
        new ResetPasswordRequestValidator().Validate(new ResetPasswordRequest { NewPassword = password })
            .IsValid.Should().BeFalse();

    // ── Search and effective access ───────────────────────────────────────────

    [Fact]
    public async Task Search_matches_login_email_and_names()
    {
        SeedUser("alpha");
        var bob = SeedUser("bob");
        bob.LastName = "Searchable";
        await _db.SaveChangesAsync();

        // The in-memory provider compares case-sensitively; SQL Server (integration test) does not.
        var result = await _sut.GetUsersAsync(1, 25, "earchab", createdBy: null, CancellationToken.None);

        result.Items.Select(u => u.LoginName).Should().Equal("bob");
    }

    [Fact]
    public async Task Inactive_role_grants_no_role_claim_or_permission()
    {
        var user = SeedUser("bob", true, ReportsRoleId, RetiredRoleId);

        var result = await _sut.GetUserByIdAsync(user.Id, CancellationToken.None);

        result.Value!.Roles.Should().Equal(RoleNames.ReportsViewer);
        result.Value.Permissions.Should().NotContain(PermissionNames.LinesWrite);
    }

    // ── Review fixes: required fields, master-agent scope, list permissions ───

    [Fact]
    public void Update_user_request_without_IsActive_is_invalid() =>
        new UpdateUserRequestValidator().Validate(new UpdateUserRequest { FirstName = "Bob" })
            .IsValid.Should().BeFalse("a forgotten isActive must not re-activate a deactivated account");

    [Fact]
    public void Update_role_request_without_permission_ids_is_invalid_but_empty_list_is_allowed()
    {
        var validator = new UpdateRoleRequestValidator();
        validator.Validate(new UpdateRoleRequest { IsActive = true }).IsValid.Should().BeFalse();
        validator.Validate(new UpdateRoleRequest { IsActive = true, PermissionIds = [] }).IsValid.Should().BeTrue();
    }

    [Fact]
    public async Task Update_called_without_IsActive_keeps_the_current_state()
    {
        var user = SeedUser("bob", isActive: false, AgentRoleId);

        var result = await _sut.UpdateUserAsync(user.Id, new UpdateUserRequest { FirstName = "Bob" }, "alice", CancellationToken.None);

        result.Value!.IsActive.Should().BeFalse();
    }

    [Fact]
    public async Task List_filtered_by_creator_shows_only_that_creators_users()
    {
        var mine = SeedUser("mine");
        mine.CreatedBy = "master1";
        SeedUser("theirs").CreatedBy = "master2";
        await _db.SaveChangesAsync();

        var result = await _sut.GetUsersAsync(1, 25, search: null, createdBy: "master1", CancellationToken.None);

        result.Items.Select(u => u.LoginName).Should().Equal("mine");
        (await _sut.WasCreatedByAsync(mine.Id, "master2", CancellationToken.None)).Should().BeFalse();
    }

    [Fact]
    public async Task SetRoles_replaces_roles_and_keeps_the_profile()
    {
        var user = SeedUser("carol", isActive: false, AgentRoleId);
        user.FirstName = "Carol";
        user.MaxLevel = "Manager";
        await _db.SaveChangesAsync();

        var result = await _sut.SetRolesAsync(user.Id, [ReportsRoleId], "alice", CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        var stored = await _db.Users.Include(u => u.UserRoles).SingleAsync(u => u.Id == user.Id);
        stored.UserRoles.Select(ur => ur.RoleId).Should().Equal(ReportsRoleId);
        (stored.FirstName, stored.MaxLevel, stored.IsActive).Should().Be(("Carol", "Manager", false));
    }

    [Fact]
    public async Task SetRoles_unknown_user_is_not_found()
    {
        (await _sut.SetRolesAsync(9999, [], "alice", CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
    }

    [Fact]
    public async Task List_filtered_by_user_type_shows_only_that_type()
    {
        SeedUser("staff");
        SeedUser("agent").UserType = UserType.Agent;
        await _db.SaveChangesAsync();

        var result = await _sut.GetUsersAsync(1, 25, search: null, createdBy: null, CancellationToken.None, UserType.Employee);

        result.Items.Select(u => u.LoginName).Should().Contain("staff").And.NotContain("agent");
    }

    [Fact]
    public async Task List_includes_each_users_permissions()
    {
        SeedUser("reporter", true, ReportsRoleId);

        var result = await _sut.GetUsersAsync(1, 25, "reporter", createdBy: null, CancellationToken.None);

        result.Items.Single().Permissions.Should().Equal(PermissionNames.ReportsView);
    }
}
