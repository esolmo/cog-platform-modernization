using AdminService.Common;
using AdminService.Models;
using AdminService.Services;
using AdminService.Services.AuthService;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace AdminService.Tests.Unit;

public class UserServiceTests
{
    private readonly Mock<IAuthServiceClient> _auth = new();
    private readonly Mock<IAuditService> _audit = new();
    private readonly UserService _sut;

    public UserServiceTests() =>
        _sut = new UserService(_auth.Object, _audit.Object, NullLogger<UserService>.Instance);

    private static AuthUser User(int id = 7, string login = "jsmith", bool isActive = true, params string[] roles) =>
        new(id, login, $"{login}@cog.test", "John", "Smith", "Employee", isActive, "Manager",
            new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), null, roles);

    private void AuditedNothing() =>
        _audit.Verify(a => a.LogAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
            It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);

    [Fact]
    public async Task GetUsers_MapsAuthUsersToTheAdminShape()
    {
        _auth.Setup(a => a.GetStaffUsersAsync(2, 10, "jo", default))
            .ReturnsAsync(Result<AuthUserPage>.Success(new AuthUserPage([User(roles: "Cashier")], 25, 2, 10)));

        var result = await _sut.GetUsersAsync(2, 10, "jo");

        var page = result.Value!;
        page.Items.Single().Should().BeEquivalentTo(new
        {
            Id = 7, Username = "jsmith", Email = "jsmith@cog.test", MaxAccessLevel = "Manager", Roles = new[] { "Cashier" }
        });
        (page.TotalPages, page.HasNext, page.HasPrevious).Should().Be((3, true, true));
    }

    [Fact]
    public async Task GetUser_NullProfileFields_BecomeEmptyStrings()
    {
        _auth.Setup(a => a.GetUserAsync(7, default)).ReturnsAsync(Result<AuthUser>.Success(
            new AuthUser(7, "bare", null, null, null, "Employee", true, null, DateTime.UtcNow, null, [])));

        var user = (await _sut.GetUserAsync(7)).Value!;

        (user.Email, user.FirstName, user.LastName, user.MaxAccessLevel).Should().Be(("", "", "", ""));
    }

    [Fact]
    public async Task CreateUser_SendsTheAuthShape_AndAudits()
    {
        AuthCreateUser? sent = null;
        _auth.Setup(a => a.CreateUserAsync(It.IsAny<AuthCreateUser>(), default))
            .Callback<AuthCreateUser, CancellationToken>((r, _) => sent = r)
            .ReturnsAsync(Result<AuthUser>.Success(User(roles: "Cashier")));

        var result = await _sut.CreateUserAsync(
            new CreateUserRequest("jsmith", "P@ssw0rd1", "jsmith@cog.test", "John", "Smith", "Manager", [9]), createdByUserId: 4);

        result.Value!.Roles.Should().Equal("Cashier");
        sent.Should().BeEquivalentTo(new AuthCreateUser("jsmith", "P@ssw0rd1", "jsmith@cog.test", "John", "Smith", "Manager", [9]));
        _audit.Verify(a => a.LogAsync(4, "user.create", "User", "7", null, It.IsAny<string?>(), null, default));
    }

    [Fact]
    public async Task CreateUser_Failure_PassesTheCodeThrough_AndDoesNotAudit()
    {
        _auth.Setup(a => a.CreateUserAsync(It.IsAny<AuthCreateUser>(), default))
            .ReturnsAsync(Result<AuthUser>.Failure("Login name already in use", "DUPLICATE_LOGIN"));

        var result = await _sut.CreateUserAsync(
            new CreateUserRequest("jsmith", "P@ssw0rd1", "j@cog.test", "J", "S", "Standard", []), 4);

        result.ErrorCode.Should().Be("DUPLICATE_LOGIN");
        AuditedNothing();
    }

    [Fact]
    public async Task UpdateUser_SendsEveryField_AndAuditsBeforeAndAfter()
    {
        _auth.Setup(a => a.GetUserAsync(7, default)).ReturnsAsync(Result<AuthUser>.Success(User(roles: "Cashier")));
        _auth.Setup(a => a.UpdateUserAsync(7, It.IsAny<AuthUpdateUser>(), default))
            .ReturnsAsync(Result<AuthUser>.Success(User(isActive: false, roles: "ReadOnly")));

        var result = await _sut.UpdateUserAsync(7,
            new UpdateUserRequest("new@cog.test", "New", "Name", "Supervisor", false, [15]), updatedByUserId: 4);

        result.Value!.IsActive.Should().BeFalse();
        _auth.Verify(a => a.UpdateUserAsync(7, It.Is<AuthUpdateUser>(u =>
            u.Email == "new@cog.test" && u.FirstName == "New" && u.LastName == "Name" && u.MaxLevel == "Supervisor"
            && !u.IsActive && u.RoleIds!.SequenceEqual(new[] { 15 })), default));
        _audit.Verify(a => a.LogAsync(4, "user.update", "User", "7",
            It.Is<string?>(s => s!.Contains("Cashier")), It.Is<string?>(s => s!.Contains("ReadOnly")), null, default));
    }

    [Fact]
    public async Task UpdateUser_LastAdministrator_IsRefused()
    {
        _auth.Setup(a => a.GetUserAsync(1, default)).ReturnsAsync(Result<AuthUser>.Success(User(1, "admin", roles: "Admin")));
        _auth.Setup(a => a.UpdateUserAsync(1, It.IsAny<AuthUpdateUser>(), default))
            .ReturnsAsync(Result<AuthUser>.Failure("This is the last active administrator", "LAST_ADMIN"));

        var result = await _sut.UpdateUserAsync(1, new UpdateUserRequest("a@cog.test", "A", "B", "Standard", false, []), 4);

        result.ErrorCode.Should().Be("LAST_ADMIN");
        AuditedNothing();
    }

    [Fact]
    public async Task AssignRoles_SendsTheCurrentProfileBackWithTheNewRoles()
    {
        var current = User(roles: "Cashier");
        _auth.Setup(a => a.GetUserAsync(7, default)).ReturnsAsync(Result<AuthUser>.Success(current));
        _auth.Setup(a => a.UpdateUserAsync(7, It.IsAny<AuthUpdateUser>(), default))
            .ReturnsAsync(Result<AuthUser>.Success(User(roles: "ReadOnly")));

        var result = await _sut.AssignRolesAsync(7, new AssignRoleRequest([15]), assignedByUserId: 4);

        result.IsSuccess.Should().BeTrue();
        _auth.Verify(a => a.UpdateUserAsync(7, It.Is<AuthUpdateUser>(u =>
            u.Email == current.Email && u.FirstName == "John" && u.LastName == "Smith" && u.MaxLevel == "Manager"
            && u.IsActive && u.RoleIds!.SequenceEqual(new[] { 15 })), default));
        _audit.Verify(a => a.LogAsync(4, "user.roles", "User", "7", It.IsAny<string?>(), It.IsAny<string?>(), null, default));
    }

    [Fact]
    public async Task AssignRoles_UnknownUser_IsNotFound()
    {
        _auth.Setup(a => a.GetUserAsync(99, default)).ReturnsAsync(Result<AuthUser>.Failure("User not found", "NOT_FOUND"));

        (await _sut.AssignRolesAsync(99, new AssignRoleRequest([1]), 4)).ErrorCode.Should().Be("NOT_FOUND");
        _auth.Verify(a => a.UpdateUserAsync(It.IsAny<int>(), It.IsAny<AuthUpdateUser>(), default), Times.Never);
    }

    [Fact]
    public async Task ResetPassword_AuditsOnSuccess()
    {
        _auth.Setup(a => a.ResetPasswordAsync(7, "N3w_P@ssword", default)).ReturnsAsync(Result<bool>.Success(true));

        (await _sut.ResetPasswordAsync(7, new ResetPasswordRequest("N3w_P@ssword"), 4)).IsSuccess.Should().BeTrue();
        _audit.Verify(a => a.LogAsync(4, "user.password_reset", "User", "7", null, null, null, default));
    }

    [Fact]
    public async Task DeleteUser_Unavailable_PassesTheCodeThrough_AndDoesNotAudit()
    {
        _auth.Setup(a => a.DeactivateUserAsync(7, default))
            .ReturnsAsync(Result<bool>.Failure("down", AuthErrorCodes.Unavailable));

        (await _sut.DeleteUserAsync(7, 4)).ErrorCode.Should().Be(AuthErrorCodes.Unavailable);
        AuditedNothing();
    }
}
