using AdminService.Common;
using AdminService.Models;
using AdminService.Services;
using AdminService.Services.AuthService;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace AdminService.Tests.Unit;

/// <summary>
/// The refusal paths of the user and role facade: auth-service down or refusing at each step,
/// grants beyond the caller's own access, and staff-only reach. Nothing is audited unless
/// auth-service applied the change.
/// </summary>
public class ServiceEdgeCaseTests
{
    private static readonly AuthPermission UsersManage  = new(16, "Users.Manage", "Admin", null);
    private static readonly AuthPermission AccountsRead = new(8, "Accounts.Read", "Accounts", null);
    private static readonly AuthPermission SystemConfig = new(18, "System.Config", "Admin", "Edit settings");

    private readonly Mock<IAuthServiceClient> _auth   = new();
    private readonly Mock<IAuditService>      _audit  = new();
    private readonly Mock<ICurrentCaller>     _caller = new();
    private readonly UserService _users;
    private readonly RoleService _roles;

    public ServiceEdgeCaseTests()
    {
        // A Users.Manage / Roles.Manage holder who is not an administrator, holding Accounts.Read.
        _caller.SetupGet(c => c.IsAdmin).Returns(false);
        _caller.SetupGet(c => c.Permissions).Returns(new HashSet<string> { "Users.Manage", "Accounts.Read" });
        var guard = new GrantGuard(_caller.Object, _auth.Object);
        _users = new UserService(_auth.Object, guard, _audit.Object, NullLogger<UserService>.Instance);
        _roles = new RoleService(_auth.Object, guard, _audit.Object, NullLogger<RoleService>.Instance);
    }

    private static Result<T> Down<T>() =>
        Result<T>.Failure("The user directory (auth-service) is unavailable.", AuthErrorCodes.Unavailable);

    private static AuthUser Staff(int id = 7, params string[] roles) =>
        new(id, "jsmith", null, null, null, "Employee", true, null, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), null, roles);

    private static AuthRole Role(int id, string name, params AuthPermission[] permissions) =>
        new(id, name, null, true, false, permissions, 0);

    private void Existing(AuthUser user) =>
        _auth.Setup(a => a.GetUserAsync(user.Id, default)).ReturnsAsync(Result<AuthUser>.Success(user));

    private void NothingAudited() =>
        _audit.Verify(a => a.LogAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
            It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);

    // ─── GrantGuard ──────────────────────────────────────────────────────────

    [Fact]
    public async Task RoleGrant_WhenTheRoleListCannotBeRead_IsNotAllowedThrough()
    {
        _auth.Setup(a => a.GetRolesAsync(default)).ReturnsAsync(Down<IReadOnlyList<AuthRole>>());

        var result = await _users.CreateUserAsync(new CreateUserRequest("jsmith", "pw", "", "", "", "", [13]), 42);

        result.ErrorCode.Should().Be(AuthErrorCodes.Unavailable, "a guard that cannot check must not wave the grant through");
        _auth.Verify(a => a.CreateUserAsync(It.IsAny<AuthCreateUser>(), default), Times.Never);
    }

    [Fact]
    public async Task PermissionGrant_WhenThePermissionListCannotBeRead_IsNotAllowedThrough()
    {
        _auth.Setup(a => a.GetPermissionsAsync(default)).ReturnsAsync(Down<IReadOnlyList<AuthPermission>>());

        var result = await _roles.CreateRoleAsync(new CreateRoleRequest("Desk", "", [8]), 42);

        result.ErrorCode.Should().Be(AuthErrorCodes.Unavailable);
        _auth.Verify(a => a.CreateRoleAsync(It.IsAny<AuthCreateRole>(), default), Times.Never);
    }

    [Fact]
    public async Task PermissionGrant_OfPermissionsTheCallerHolds_IsAllowed()
    {
        _auth.Setup(a => a.GetPermissionsAsync(default)).ReturnsAsync(Result<IReadOnlyList<AuthPermission>>.Success([AccountsRead, SystemConfig]));
        _auth.Setup(a => a.CreateRoleAsync(It.IsAny<AuthCreateRole>(), default))
            .ReturnsAsync(Result<AuthRole>.Success(Role(30, "Desk", AccountsRead)));

        var result = await _roles.CreateRoleAsync(new CreateRoleRequest("Desk", "", [8]), 42);

        result.IsSuccess.Should().BeTrue(result.Error);
    }

    [Fact]
    public async Task RoleGrant_WithNoRolesRequested_NeedsNoCheck()
    {
        _auth.Setup(a => a.CreateUserAsync(It.IsAny<AuthCreateUser>(), default)).ReturnsAsync(Result<AuthUser>.Success(Staff()));

        var result = await _users.CreateUserAsync(new CreateUserRequest("jsmith", "pw", "", "", "", "", []), 42);

        result.IsSuccess.Should().BeTrue();
        _auth.Verify(a => a.GetRolesAsync(default), Times.Never);
    }

    // ─── RoleService ─────────────────────────────────────────────────────────

    [Fact]
    public async Task RoleReads_WhenAuthServiceIsDown_PassTheFailureOn()
    {
        _auth.Setup(a => a.GetRolesAsync(default)).ReturnsAsync(Down<IReadOnlyList<AuthRole>>());
        _auth.Setup(a => a.GetPermissionsAsync(default)).ReturnsAsync(Down<IReadOnlyList<AuthPermission>>());

        (await _roles.GetRolesAsync()).ErrorCode.Should().Be(AuthErrorCodes.Unavailable);
        (await _roles.GetPermissionsAsync()).ErrorCode.Should().Be(AuthErrorCodes.Unavailable);
    }

    [Fact]
    public async Task RoleDto_FillsMissingDescriptionsAndSortsPermissions()
    {
        _auth.Setup(a => a.GetRoleAsync(5, default))
            .ReturnsAsync(Result<AuthRole>.Success(Role(5, "Ops", SystemConfig, AccountsRead, UsersManage)));

        var role = (await _roles.GetRoleAsync(5)).Value!;

        role.Description.Should().BeEmpty();
        role.Permissions.Select(p => p.Name).Should().Equal("Accounts.Read", "System.Config", "Users.Manage");
        role.Permissions.Single(p => p.Name == "System.Config").Description.Should().Be("Edit settings");
        role.Permissions.Single(p => p.Name == "Accounts.Read").Description.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateRole_OfAnUnknownRole_IsNotFound_AndNotAudited()
    {
        _auth.Setup(a => a.GetRoleAsync(99, default)).ReturnsAsync(Result<AuthRole>.Failure("Not found.", AuthErrorCodes.NotFound));

        var result = await _roles.UpdateRoleAsync(99, new UpdateRoleRequest("", true, []), 42);

        result.ErrorCode.Should().Be(AuthErrorCodes.NotFound);
        NothingAudited();
    }

    [Fact]
    public async Task UpdateRole_AddingAPermissionTheCallerLacks_IsRefusedBeforeAuthService()
    {
        _auth.Setup(a => a.GetRoleAsync(5, default)).ReturnsAsync(Result<AuthRole>.Success(Role(5, "Desk", AccountsRead)));
        _auth.Setup(a => a.GetPermissionsAsync(default)).ReturnsAsync(Result<IReadOnlyList<AuthPermission>>.Success([AccountsRead, SystemConfig]));

        var result = await _roles.UpdateRoleAsync(5, new UpdateRoleRequest("", true, [8, 18]), 42);

        result.ErrorCode.Should().Be(GrantGuard.Escalation);
        result.Error.Should().Contain("System.Config");
        _auth.Verify(a => a.UpdateRoleAsync(It.IsAny<int>(), It.IsAny<AuthUpdateRole>(), default), Times.Never);
    }

    [Fact]
    public async Task UpdateRole_RefusedByAuthService_IsNotAudited()
    {
        _auth.Setup(a => a.GetRoleAsync(5, default)).ReturnsAsync(Result<AuthRole>.Success(Role(5, "Desk", AccountsRead)));
        _auth.Setup(a => a.UpdateRoleAsync(5, It.IsAny<AuthUpdateRole>(), default))
            .ReturnsAsync(Result<AuthRole>.Failure("System roles cannot change.", "SYSTEM_ROLE"));

        var result = await _roles.UpdateRoleAsync(5, new UpdateRoleRequest("", true, [8]), 42);

        result.ErrorCode.Should().Be("SYSTEM_ROLE");
        NothingAudited();
    }

    [Fact]
    public async Task DeleteRole_OfAnUnknownRole_IsNotFound()
    {
        _auth.Setup(a => a.GetRoleAsync(99, default)).ReturnsAsync(Result<AuthRole>.Failure("Not found.", AuthErrorCodes.NotFound));

        (await _roles.DeleteRoleAsync(99, 42)).ErrorCode.Should().Be(AuthErrorCodes.NotFound);
        _auth.Verify(a => a.DeleteRoleAsync(It.IsAny<int>(), default), Times.Never);
    }

    // ─── UserService ─────────────────────────────────────────────────────────

    [Fact]
    public async Task GetUsers_WithAZeroPageSize_HasNoPages()
    {
        _auth.Setup(a => a.GetStaffUsersAsync(1, 0, null, default))
            .ReturnsAsync(Result<AuthUserPage>.Success(new AuthUserPage([], 3, 1, 0)));

        var page = (await _users.GetUsersAsync(1, 0, null)).Value!;

        page.TotalPages.Should().Be(0);
        page.HasNext.Should().BeFalse();
        page.HasPrevious.Should().BeFalse();
    }

    [Fact]
    public async Task GetUsers_OnTheLastPage_HasPreviousButNoNext()
    {
        _auth.Setup(a => a.GetStaffUsersAsync(3, 10, null, default))
            .ReturnsAsync(Result<AuthUserPage>.Success(new AuthUserPage([Staff()], 21, 3, 10)));

        var page = (await _users.GetUsersAsync(3, 10, null)).Value!;

        page.TotalPages.Should().Be(3);
        page.HasNext.Should().BeFalse();
        page.HasPrevious.Should().BeTrue();
        page.Items.Single().Email.Should().BeEmpty("missing profile fields become empty strings");
        page.Items.Single().MaxAccessLevel.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateUser_OfAnUnknownUser_IsNotFound_AndNotAudited()
    {
        _auth.Setup(a => a.GetUserAsync(99, default)).ReturnsAsync(Result<AuthUser>.Failure("Not found.", AuthErrorCodes.NotFound));

        var result = await _users.UpdateUserAsync(99, new UpdateUserRequest("", "", "", "", true, []), 42);

        result.ErrorCode.Should().Be(AuthErrorCodes.NotFound);
        NothingAudited();
    }

    [Fact]
    public async Task UpdateUser_GrantingTheAdminRole_IsRefusedBeforeAuthService()
    {
        Existing(Staff(7, "Cashier"));
        _auth.Setup(a => a.GetRolesAsync(default)).ReturnsAsync(Result<IReadOnlyList<AuthRole>>.Success(
            [Role(5, "Admin", UsersManage), Role(13, "Cashier", AccountsRead)]));

        var result = await _users.UpdateUserAsync(7, new UpdateUserRequest("", "", "", "", true, [13, 5]), 42);

        result.ErrorCode.Should().Be(GrantGuard.Escalation);
        _auth.Verify(a => a.UpdateUserAsync(It.IsAny<int>(), It.IsAny<AuthUpdateUser>(), default), Times.Never);
    }

    [Fact]
    public async Task ResetPassword_OfAnAgentLogin_LooksUnknown()
    {
        Existing(Staff(7) with { UserType = "Agent" });

        var result = await _users.ResetPasswordAsync(7, new ResetPasswordRequest("Secret123!"), 42);

        result.ErrorCode.Should().Be(AuthErrorCodes.NotFound);
        _auth.Verify(a => a.ResetPasswordAsync(It.IsAny<int>(), It.IsAny<string>(), default), Times.Never);
    }

    [Fact]
    public async Task ResetPassword_RefusedByAuthService_IsNotAudited()
    {
        Existing(Staff());
        _auth.Setup(a => a.ResetPasswordAsync(7, "weak", default))
            .ReturnsAsync(Result<bool>.Failure("Password too short.", AuthErrorCodes.InvalidRequest));

        (await _users.ResetPasswordAsync(7, new ResetPasswordRequest("weak"), 42)).ErrorCode.Should().Be(AuthErrorCodes.InvalidRequest);
        NothingAudited();
    }

    [Fact]
    public async Task DeleteUser_OfAnUnknownUser_IsNotFound()
    {
        _auth.Setup(a => a.GetUserAsync(99, default)).ReturnsAsync(Result<AuthUser>.Failure("Not found.", AuthErrorCodes.NotFound));

        (await _users.DeleteUserAsync(99, 42)).ErrorCode.Should().Be(AuthErrorCodes.NotFound);
        _auth.Verify(a => a.DeactivateUserAsync(It.IsAny<int>(), default), Times.Never);
    }

    [Fact]
    public async Task DeleteUser_TheLastAdministrator_IsRefusedByAuthService_AndNotAudited()
    {
        Existing(Staff(7, "Admin"));
        _auth.Setup(a => a.DeactivateUserAsync(7, default)).ReturnsAsync(Result<bool>.Failure("Last admin.", "LAST_ADMIN"));

        (await _users.DeleteUserAsync(7, 42)).ErrorCode.Should().Be("LAST_ADMIN");
        NothingAudited();
    }

    [Fact]
    public async Task DeleteUser_Deactivates_AndAuditsWhoDidIt()
    {
        Existing(Staff(7, "Desk"));
        _auth.Setup(a => a.DeactivateUserAsync(7, default)).ReturnsAsync(Result<bool>.Success(true));

        (await _users.DeleteUserAsync(7, 42)).Value.Should().BeTrue();
        _audit.Verify(a => a.LogAsync(42, "user.delete", "User", "7",
            It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task AssignRoles_OfAnUnknownUser_IsNotFound()
    {
        _auth.Setup(a => a.GetUserAsync(99, default)).ReturnsAsync(Result<AuthUser>.Failure("Not found.", AuthErrorCodes.NotFound));

        (await _users.AssignRolesAsync(99, new AssignRoleRequest([13]), 42)).ErrorCode.Should().Be(AuthErrorCodes.NotFound);
    }

    [Fact]
    public async Task AssignRoles_ARoleCarryingPermissionsTheCallerLacks_IsRefused()
    {
        Existing(Staff(7));
        _auth.Setup(a => a.GetRolesAsync(default)).ReturnsAsync(Result<IReadOnlyList<AuthRole>>.Success(
            [Role(21, "Config", SystemConfig)]));

        var result = await _users.AssignRolesAsync(7, new AssignRoleRequest([21]), 42);

        result.ErrorCode.Should().Be(GrantGuard.Escalation);
        result.Error.Should().Contain("System.Config");
        _auth.Verify(a => a.SetRolesAsync(It.IsAny<int>(), It.IsAny<IReadOnlyList<int>>(), default), Times.Never);
    }

    [Fact]
    public async Task AssignRoles_RefusedByAuthService_IsNotAudited()
    {
        Existing(Staff(7));
        _auth.Setup(a => a.GetRolesAsync(default)).ReturnsAsync(Result<IReadOnlyList<AuthRole>>.Success([Role(13, "Cashier", AccountsRead)]));
        _auth.Setup(a => a.SetRolesAsync(7, It.IsAny<IReadOnlyList<int>>(), default))
            .ReturnsAsync(Result<AuthUser>.Failure("No such role.", "ROLE_NOT_FOUND"));

        (await _users.AssignRolesAsync(7, new AssignRoleRequest([13]), 42)).ErrorCode.Should().Be("ROLE_NOT_FOUND");
        NothingAudited();
    }
}
