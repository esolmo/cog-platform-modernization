using AuthService.Data;
using AuthService.Entities;
using AuthService.Models.Requests;
using AuthService.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AuthService.Tests.Unit;

public class RoleServiceTests : IDisposable
{
    private const int AdminRoleId = 1, CustomRoleId = 2;
    private const int ReportsViewId = 1, ReportsExportId = 2, LinesWriteId = 3;

    private readonly AuthDbContext _db;
    private readonly RoleService   _sut;

    public RoleServiceTests()
    {
        _db = new AuthDbContext(new DbContextOptionsBuilder<AuthDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _sut = new RoleService(_db, NullLogger<RoleService>.Instance);

        _db.Permissions.AddRange(
            new Permission { Id = ReportsViewId,   Name = PermissionNames.ReportsView,   Category = "Reports" },
            new Permission { Id = ReportsExportId, Name = PermissionNames.ReportsExport, Category = "Reports" },
            new Permission { Id = LinesWriteId,    Name = PermissionNames.LinesWrite,    Category = "Lines" });
        _db.Roles.AddRange(
            new Role { Id = AdminRoleId,  Name = RoleNames.Admin, IsSystemRole = true },
            new Role { Id = CustomRoleId, Name = "Auditor",
                       RolePermissions = { new RolePermission { PermissionId = ReportsViewId } } });
        _db.SaveChanges();
    }

    public void Dispose() => _db.Dispose();

    private void AssignRole(int roleId)
    {
        _db.Users.Add(new ApplicationUser
        {
            LoginName = $"user{Guid.NewGuid():N}", PasswordHash = "x", UserRoles = { new UserRole { RoleId = roleId } }
        });
        _db.SaveChanges();
    }

    [Fact]
    public async Task List_includes_permissions_and_user_counts()
    {
        AssignRole(CustomRoleId);
        AssignRole(CustomRoleId);

        var roles = await _sut.GetRolesAsync(CancellationToken.None);

        var auditor = roles.Single(r => r.Name == "Auditor");
        auditor.UserCount.Should().Be(2);
        auditor.Permissions.Select(p => p.Name).Should().Equal(PermissionNames.ReportsView);
        roles.Single(r => r.Name == RoleNames.Admin).IsSystemRole.Should().BeTrue();
    }

    [Fact]
    public async Task Create_adds_non_system_role_with_permissions()
    {
        var result = await _sut.CreateRoleAsync(new CreateRoleRequest
        {
            Name = "Exporter", Description = "Exports reports", PermissionIds = [ReportsViewId, ReportsExportId]
        }, "alice", CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.IsSystemRole.Should().BeFalse();
        result.Value.Permissions.Select(p => p.Id).Should().BeEquivalentTo([ReportsViewId, ReportsExportId]);
        (await _db.Roles.SingleAsync(r => r.Name == "Exporter")).CreatedBy.Should().Be("alice");
    }

    [Fact]
    public async Task Create_duplicate_name_is_refused() =>
        (await _sut.CreateRoleAsync(new CreateRoleRequest { Name = "Auditor" }, "alice", CancellationToken.None))
            .ErrorCode.Should().Be("DUPLICATE_ROLE");

    [Fact]
    public async Task Create_with_unknown_permission_is_refused_and_adds_nothing()
    {
        var result = await _sut.CreateRoleAsync(
            new CreateRoleRequest { Name = "Broken", PermissionIds = [999] }, "alice", CancellationToken.None);

        result.ErrorCode.Should().Be("PERMISSION_NOT_FOUND");
        (await _db.Roles.AnyAsync(r => r.Name == "Broken")).Should().BeFalse();
    }

    [Fact]
    public async Task Update_replaces_permissions()
    {
        var result = await _sut.UpdateRoleAsync(CustomRoleId, new UpdateRoleRequest
        {
            Description = "changed", IsActive = true, PermissionIds = [ReportsExportId, LinesWriteId]
        }, "alice", CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.Description.Should().Be("changed");
        result.Value.Permissions.Select(p => p.Id).Should().BeEquivalentTo([ReportsExportId, LinesWriteId]);
    }

    [Fact]
    public async Task System_role_cannot_be_deactivated_but_its_permissions_can_change()
    {
        (await _sut.UpdateRoleAsync(AdminRoleId, new UpdateRoleRequest { IsActive = false }, "alice", CancellationToken.None))
            .ErrorCode.Should().Be("SYSTEM_ROLE");

        var result = await _sut.UpdateRoleAsync(AdminRoleId,
            new UpdateRoleRequest { IsActive = true, PermissionIds = [LinesWriteId] }, "alice", CancellationToken.None);
        result.IsSuccess.Should().BeTrue(result.Error);
    }

    [Fact]
    public async Task System_role_cannot_be_deleted() =>
        (await _sut.DeleteRoleAsync(AdminRoleId, "alice", CancellationToken.None)).ErrorCode.Should().Be("SYSTEM_ROLE");

    [Fact]
    public async Task Role_held_by_users_cannot_be_deleted()
    {
        AssignRole(CustomRoleId);

        (await _sut.DeleteRoleAsync(CustomRoleId, "alice", CancellationToken.None)).ErrorCode.Should().Be("ROLE_IN_USE");
        (await _db.Roles.AnyAsync(r => r.Id == CustomRoleId)).Should().BeTrue();
    }

    [Fact]
    public async Task Unused_custom_role_is_deleted()
    {
        (await _sut.DeleteRoleAsync(CustomRoleId, "alice", CancellationToken.None)).IsSuccess.Should().BeTrue();
        (await _db.Roles.AnyAsync(r => r.Id == CustomRoleId)).Should().BeFalse();
    }

    [Fact]
    public async Task Unknown_role_is_not_found()
    {
        (await _sut.GetRoleAsync(404, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
        (await _sut.UpdateRoleAsync(404, new UpdateRoleRequest(), "a", CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
        (await _sut.DeleteRoleAsync(404, "a", CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
    }

    [Fact]
    public async Task Permissions_are_listed_by_category()
    {
        var permissions = await _sut.GetPermissionsAsync(CancellationToken.None);
        permissions.Select(p => p.Category).Should().Equal("Lines", "Reports", "Reports");
    }

    [Theory]
    [InlineData("1Starts")]
    [InlineData("has space")]
    [InlineData("comma,role")]
    [InlineData("")]
    public void Role_names_must_be_plain_identifiers(string name) =>
        new CreateRoleRequestValidator().Validate(new CreateRoleRequest { Name = name }).IsValid.Should().BeFalse();
}
