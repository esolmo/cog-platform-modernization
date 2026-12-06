using AdminService.Common;
using AdminService.Models;
using AdminService.Services;
using AdminService.Services.AuthService;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace AdminService.Tests.Unit;

public class RoleServiceTests
{
    private readonly Mock<IAuthServiceClient> _auth = new();
    private readonly Mock<IAuditService> _audit = new();
    private readonly Mock<ICurrentCaller> _caller = new();
    private readonly RoleService _sut;

    public RoleServiceTests()
    {
        _caller.SetupGet(c => c.IsAdmin).Returns(true);
        _caller.SetupGet(c => c.Permissions).Returns(new HashSet<string>());
        _sut = new RoleService(_auth.Object, new GrantGuard(_caller.Object, _auth.Object), _audit.Object,
            NullLogger<RoleService>.Instance);
    }

    private static readonly AuthPermission AccountsRead = new(8, "Accounts.Read", "Accounts", "View customer account details");
    private static readonly AuthPermission WagersRead = new(2, "Wagers.Read", "Wagers", null);

    private static AuthRole Role(int id, string name, bool isActive = true, params AuthPermission[] permissions) =>
        new(id, name, null, isActive, IsSystemRole: false, permissions, UserCount: 2);

    [Fact]
    public async Task GetRoles_SortsByName_AndPermissionsByCategory()
    {
        _auth.Setup(a => a.GetRolesAsync(default)).ReturnsAsync(Result<IReadOnlyList<AuthRole>>.Success(
            [Role(12, "TicketWriter", true, WagersRead, AccountsRead), Role(13, "Cashier")]));

        var roles = (await _sut.GetRolesAsync()).Value!;

        roles.Select(r => r.Name).Should().Equal("Cashier", "TicketWriter");
        roles[1].Permissions.Select(p => p.Name).Should().Equal("Accounts.Read", "Wagers.Read");
        roles[1].Description.Should().BeEmpty();
        roles[1].UserCount.Should().Be(2);
    }

    [Fact]
    public async Task GetPermissions_AreAuthServicesNames()
    {
        _auth.Setup(a => a.GetPermissionsAsync(default))
            .ReturnsAsync(Result<IReadOnlyList<AuthPermission>>.Success([WagersRead, AccountsRead]));

        var permissions = (await _sut.GetPermissionsAsync()).Value!;

        permissions.Select(p => p.Name).Should().Equal("Accounts.Read", "Wagers.Read");
        permissions[1].Description.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateRole_ForwardsAndAudits()
    {
        _auth.Setup(a => a.CreateRoleAsync(It.IsAny<AuthCreateRole>(), default))
            .ReturnsAsync(Result<AuthRole>.Success(Role(20, "Auditor", true, AccountsRead)));

        var result = await _sut.CreateRoleAsync(new CreateRoleRequest("Auditor", "Reads accounts", [8]), createdByUserId: 4);

        result.Value!.Permissions.Single().Name.Should().Be("Accounts.Read");
        _auth.Verify(a => a.CreateRoleAsync(It.Is<AuthCreateRole>(r =>
            r.Name == "Auditor" && r.Description == "Reads accounts" && r.PermissionIds.SequenceEqual(new[] { 8 })), default));
        _audit.Verify(a => a.LogAsync(4, "role.create", "Role", "20", null, It.Is<string?>(s => s!.Contains("Accounts.Read")), null, default));
    }

    [Fact]
    public async Task CreateRole_Duplicate_PassesTheCodeThrough()
    {
        _auth.Setup(a => a.CreateRoleAsync(It.IsAny<AuthCreateRole>(), default))
            .ReturnsAsync(Result<AuthRole>.Failure("Role 'Cashier' already exists", "DUPLICATE_ROLE"));

        (await _sut.CreateRoleAsync(new CreateRoleRequest("Cashier", "", []), 4)).ErrorCode.Should().Be("DUPLICATE_ROLE");
    }

    [Fact]
    public async Task UpdateRole_AuditsThePermissionChange()
    {
        _auth.Setup(a => a.GetRoleAsync(12, default)).ReturnsAsync(Result<AuthRole>.Success(Role(12, "TicketWriter", true, WagersRead)));
        _auth.Setup(a => a.UpdateRoleAsync(12, It.IsAny<AuthUpdateRole>(), default))
            .ReturnsAsync(Result<AuthRole>.Success(Role(12, "TicketWriter", true, AccountsRead)));

        var result = await _sut.UpdateRoleAsync(12, new UpdateRoleRequest("d", true, [8]), updatedByUserId: 4);

        result.IsSuccess.Should().BeTrue();
        _audit.Verify(a => a.LogAsync(4, "role.update", "Role", "12",
            It.Is<string?>(s => s!.Contains("Wagers.Read")), It.Is<string?>(s => s!.Contains("Accounts.Read")), null, default));
    }

    [Fact]
    public async Task DeleteRole_InUse_IsRefused_AndNotAudited()
    {
        _auth.Setup(a => a.GetRoleAsync(13, default)).ReturnsAsync(Result<AuthRole>.Success(Role(13, "Cashier")));
        _auth.Setup(a => a.DeleteRoleAsync(13, default)).ReturnsAsync(Result<bool>.Failure("in use", "ROLE_IN_USE"));

        (await _sut.DeleteRoleAsync(13, 4)).ErrorCode.Should().Be("ROLE_IN_USE");
        _audit.Verify(a => a.LogAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
            It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task DeleteRole_AuditsTheName()
    {
        _auth.Setup(a => a.GetRoleAsync(13, default)).ReturnsAsync(Result<AuthRole>.Success(Role(13, "Cashier")));
        _auth.Setup(a => a.DeleteRoleAsync(13, default)).ReturnsAsync(Result<bool>.Success(true));

        (await _sut.DeleteRoleAsync(13, 4)).IsSuccess.Should().BeTrue();
        _audit.Verify(a => a.LogAsync(4, "role.delete", "Role", "13", It.Is<string?>(s => s!.Contains("Cashier")), null, null, default));
    }

    // ── No granting beyond your own access ────────────────────────────────────────

    private void CallerHolds(params string[] permissions)
    {
        _caller.SetupGet(c => c.IsAdmin).Returns(false);
        _caller.SetupGet(c => c.Permissions).Returns(permissions.ToHashSet());
        _auth.Setup(a => a.GetPermissionsAsync(default)).ReturnsAsync(Result<IReadOnlyList<AuthPermission>>.Success(
            [WagersRead, AccountsRead, new AuthPermission(16, "Users.Manage", "Admin", null)]));
    }

    [Fact]
    public async Task NonAdministrator_CannotAddAPermissionTheyLack_ToTheirRole()
    {
        CallerHolds("Roles.Manage", "Wagers.Read");
        _auth.Setup(a => a.GetRoleAsync(12, default)).ReturnsAsync(Result<AuthRole>.Success(Role(12, "Ops", true, WagersRead)));

        var result = await _sut.UpdateRoleAsync(12, new UpdateRoleRequest("d", true, [2, 16]), 4);

        result.ErrorCode.Should().Be(GrantGuard.Escalation);
        result.Error.Should().Contain("Users.Manage");
        _auth.Verify(a => a.UpdateRoleAsync(It.IsAny<int>(), It.IsAny<AuthUpdateRole>(), default), Times.Never);
    }

    [Fact]
    public async Task NonAdministrator_MayKeepPermissionsTheRoleAlreadyHas()
    {
        CallerHolds("Roles.Manage");
        _auth.Setup(a => a.GetRoleAsync(12, default)).ReturnsAsync(Result<AuthRole>.Success(Role(12, "Ops", true, AccountsRead)));
        _auth.Setup(a => a.UpdateRoleAsync(12, It.IsAny<AuthUpdateRole>(), default))
            .ReturnsAsync(Result<AuthRole>.Success(Role(12, "Ops", false, AccountsRead)));

        (await _sut.UpdateRoleAsync(12, new UpdateRoleRequest("d", false, [8]), 4)).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task NonAdministrator_CannotCreateARoleWithPermissionsTheyLack()
    {
        CallerHolds("Roles.Manage", "Wagers.Read");

        var result = await _sut.CreateRoleAsync(new CreateRoleRequest("Sneaky", "", [2, 8]), 4);

        result.ErrorCode.Should().Be(GrantGuard.Escalation);
        _auth.Verify(a => a.CreateRoleAsync(It.IsAny<AuthCreateRole>(), default), Times.Never);
    }
}
