using System.Security.Claims;
using AdminService.Common;
using AdminService.Controllers;
using AdminService.Models;
using AdminService.Services;
using AdminService.Services.AuthService;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Moq;

namespace AdminService.Tests.Unit;

internal static class ActionResults
{
    public static int? StatusOf(this IActionResult result) => (result as IStatusCodeActionResult)?.StatusCode;

    public static int? StatusOf<T>(this ActionResult<T> result) => (result.Result as IStatusCodeActionResult)?.StatusCode;

    public static object? ValueOf<T>(this ActionResult<T> result) => (result.Result as ObjectResult)?.Value;

    public static string? CodeOf(this IActionResult result) =>
        (result as ObjectResult)?.Value?.GetType().GetProperty("code")?.GetValue(((ObjectResult)result).Value) as string;

    public static string? CodeOf<T>(this ActionResult<T> result) => result.Result!.CodeOf();
}

/// <summary>The controllers stamp the caller's auth-service id on every write (the audit trail's user).</summary>
public class RolesControllerTests
{
    private const int CallerId = 42;

    private readonly Mock<IRoleService>   _roles  = new();
    private readonly Mock<ICurrentCaller> _caller = new();
    private readonly RolesController      _sut;

    public RolesControllerTests()
    {
        _caller.SetupGet(c => c.UserId).Returns(CallerId);
        _sut = new RolesController(_roles.Object, _caller.Object);
    }

    private static RoleDto Role(int id = 3) => new(id, "Cashier", "", true, false, [], 0);
    private static Result<T> Fail<T>(string code) => Result<T>.Failure("nope", code);

    [Fact]
    public async Task Reads_AnswerOkOrTheMappedError()
    {
        _roles.Setup(r => r.GetRolesAsync(default)).ReturnsAsync(Result<IReadOnlyList<RoleDto>>.Success([Role()]));
        _roles.Setup(r => r.GetRoleAsync(3, default)).ReturnsAsync(Fail<RoleDto>(AuthErrorCodes.NotFound));
        _roles.Setup(r => r.GetPermissionsAsync(default))
            .ReturnsAsync(Fail<IReadOnlyList<PermissionDto>>(AuthErrorCodes.Unavailable));

        (await _sut.GetRoles()).StatusOf().Should().Be(200);
        (await _sut.GetRole(3)).StatusOf().Should().Be(404);
        (await _sut.GetPermissions()).StatusOf().Should().Be(503);
    }

    [Fact]
    public async Task Reads_OnFailureAndSuccessTheOtherWayRound()
    {
        _roles.Setup(r => r.GetRolesAsync(default)).ReturnsAsync(Fail<IReadOnlyList<RoleDto>>(AuthErrorCodes.Rejected));
        _roles.Setup(r => r.GetRoleAsync(3, default)).ReturnsAsync(Result<RoleDto>.Success(Role()));
        _roles.Setup(r => r.GetPermissionsAsync(default)).ReturnsAsync(Result<IReadOnlyList<PermissionDto>>.Success([]));

        (await _sut.GetRoles()).StatusOf().Should().Be(502);
        (await _sut.GetRole(3)).ValueOf().Should().Be(Role());
        (await _sut.GetPermissions()).StatusOf().Should().Be(200);
    }

    [Fact]
    public async Task CreateRole_IsAttributedToTheCaller_AndPointsAtTheNewRole()
    {
        var request = new CreateRoleRequest("Cashier", "", [1]);
        _roles.Setup(r => r.CreateRoleAsync(request, CallerId, default)).ReturnsAsync(Result<RoleDto>.Success(Role(9)));

        var result = await _sut.CreateRole(request);

        result.Result.Should().BeOfType<CreatedAtActionResult>().Which.RouteValues!["id"].Should().Be(9);
    }

    [Theory]
    [InlineData(GrantGuard.Escalation, 403)]
    [InlineData("DUPLICATE_ROLE", 409)]
    [InlineData("PERMISSION_NOT_FOUND", 400)]
    public async Task CreateRole_Refusals_MapToTheirStatus(string code, int status)
    {
        _roles.Setup(r => r.CreateRoleAsync(It.IsAny<CreateRoleRequest>(), CallerId, default)).ReturnsAsync(Fail<RoleDto>(code));

        var result = await _sut.CreateRole(new CreateRoleRequest("x", "", []));

        result.StatusOf().Should().Be(status);
        result.CodeOf().Should().Be(code);
    }

    [Fact]
    public async Task UpdateAndDelete_AreAttributedToTheCaller()
    {
        var request = new UpdateRoleRequest("", true, []);
        _roles.Setup(r => r.UpdateRoleAsync(3, request, CallerId, default)).ReturnsAsync(Result<RoleDto>.Success(Role()));
        _roles.Setup(r => r.DeleteRoleAsync(3, CallerId, default)).ReturnsAsync(Result<bool>.Success(true));
        _roles.Setup(r => r.UpdateRoleAsync(4, request, CallerId, default)).ReturnsAsync(Fail<RoleDto>("SYSTEM_ROLE"));
        _roles.Setup(r => r.DeleteRoleAsync(4, CallerId, default)).ReturnsAsync(Fail<bool>("ROLE_IN_USE"));

        (await _sut.UpdateRole(3, request)).StatusOf().Should().Be(200);
        (await _sut.DeleteRole(3)).StatusOf().Should().Be(204);
        (await _sut.UpdateRole(4, request)).StatusOf().Should().Be(409);
        (await _sut.DeleteRole(4)).StatusOf().Should().Be(409);
    }
}

public class UsersControllerTests
{
    private const int CallerId = 42;

    private readonly Mock<IUserService>   _users  = new();
    private readonly Mock<ICurrentCaller> _caller = new();
    private readonly UsersController      _sut;

    public UsersControllerTests()
    {
        _caller.SetupGet(c => c.UserId).Returns(CallerId);
        _sut = new UsersController(_users.Object, _caller.Object);
    }

    private static UserDto User(int id = 7) =>
        new(id, "jsmith", "", "", "", true, "", new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), null, []);

    private static Result<T> Fail<T>(string code) => Result<T>.Failure("nope", code);

    [Fact]
    public async Task Reads_AnswerOkOrTheMappedError()
    {
        _users.Setup(u => u.GetUsersAsync(1, 20, "jo", default))
            .ReturnsAsync(Result<UserPagedResult>.Success(new UserPagedResult([User()], 1, 1, 20, 1, false, false)));
        _users.Setup(u => u.GetUserAsync(7, default)).ReturnsAsync(Result<UserDto>.Success(User()));
        _users.Setup(u => u.GetUsersAsync(1, 20, "down", default)).ReturnsAsync(Fail<UserPagedResult>(AuthErrorCodes.Unavailable));
        _users.Setup(u => u.GetUserAsync(8, default)).ReturnsAsync(Fail<UserDto>(AuthErrorCodes.NotFound));

        (await _sut.GetUsers(search: "jo")).StatusOf().Should().Be(200);
        (await _sut.GetUser(7)).ValueOf().Should().Be(User());
        (await _sut.GetUsers(search: "down")).StatusOf().Should().Be(503);
        (await _sut.GetUser(8)).StatusOf().Should().Be(404);
    }

    [Fact]
    public async Task CreateUser_IsAttributedToTheCaller_AndPointsAtTheNewUser()
    {
        var request = new CreateUserRequest("jsmith", "Secret123!", "", "", "", "", []);
        _users.Setup(u => u.CreateUserAsync(request, CallerId, default)).ReturnsAsync(Result<UserDto>.Success(User(11)));

        var result = await _sut.CreateUser(request);

        result.Result.Should().BeOfType<CreatedAtActionResult>().Which.RouteValues!["id"].Should().Be(11);
    }

    [Theory]
    [InlineData("DUPLICATE_LOGIN", 409)]
    [InlineData(GrantGuard.Escalation, 403)]
    [InlineData(AuthErrorCodes.InvalidRequest, 400)]
    public async Task CreateUser_Refusals_MapToTheirStatus(string code, int status)
    {
        _users.Setup(u => u.CreateUserAsync(It.IsAny<CreateUserRequest>(), CallerId, default)).ReturnsAsync(Fail<UserDto>(code));

        (await _sut.CreateUser(new CreateUserRequest("x", "y", "", "", "", "", []))).StatusOf().Should().Be(status);
    }

    [Fact]
    public async Task Writes_AreAttributedToTheCaller_AndMapTheirOutcome()
    {
        var update = new UpdateUserRequest("", "", "", "", true, []);
        var reset  = new ResetPasswordRequest("Secret123!");
        var roles  = new AssignRoleRequest([3]);
        _users.Setup(u => u.UpdateUserAsync(7, update, CallerId, default)).ReturnsAsync(Result<UserDto>.Success(User()));
        _users.Setup(u => u.ResetPasswordAsync(7, reset, CallerId, default)).ReturnsAsync(Result<bool>.Success(true));
        _users.Setup(u => u.DeleteUserAsync(7, CallerId, default)).ReturnsAsync(Result<bool>.Success(true));
        _users.Setup(u => u.AssignRolesAsync(7, roles, CallerId, default)).ReturnsAsync(Result<bool>.Success(true));
        _users.Setup(u => u.UpdateUserAsync(8, update, CallerId, default)).ReturnsAsync(Fail<UserDto>(AuthErrorCodes.NotFound));
        _users.Setup(u => u.ResetPasswordAsync(8, reset, CallerId, default)).ReturnsAsync(Fail<bool>(AuthErrorCodes.InvalidRequest));
        _users.Setup(u => u.DeleteUserAsync(8, CallerId, default)).ReturnsAsync(Fail<bool>("LAST_ADMIN"));
        _users.Setup(u => u.AssignRolesAsync(8, roles, CallerId, default)).ReturnsAsync(Fail<bool>(GrantGuard.Escalation));

        (await _sut.UpdateUser(7, update)).StatusOf().Should().Be(200);
        (await _sut.ResetPassword(7, reset)).StatusOf().Should().Be(204);
        (await _sut.DeleteUser(7)).StatusOf().Should().Be(204);
        (await _sut.AssignRoles(7, roles)).StatusOf().Should().Be(204);
        (await _sut.UpdateUser(8, update)).StatusOf().Should().Be(404);
        (await _sut.ResetPassword(8, reset)).StatusOf().Should().Be(400);
        (await _sut.DeleteUser(8)).StatusOf().Should().Be(409);
        (await _sut.AssignRoles(8, roles)).StatusOf().Should().Be(403);
    }
}

public class ConfigControllerTests
{
    private const int CallerId = 42;

    private readonly Mock<ISystemConfigService> _config = new();
    private readonly Mock<ICurrentCaller>       _caller = new();
    private readonly ConfigController           _sut;

    public ConfigControllerTests()
    {
        _caller.SetupGet(c => c.UserId).Returns(CallerId);
        _sut = new ConfigController(_config.Object, _caller.Object);
    }

    private static readonly SystemConfigDto Entry =
        new(1, "Site.Name", "COG", "General", "Shown in the header", false, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));

    [Fact]
    public async Task GetAll_PassesTheCategoryFilter()
    {
        _config.Setup(c => c.GetAllAsync("General", default)).ReturnsAsync([Entry]);

        var result = await _sut.GetAll("General");

        result.ValueOf().Should().BeEquivalentTo(new[] { Entry });
    }

    [Fact]
    public async Task Get_AnUnknownKey_IsNotFound()
    {
        _config.Setup(c => c.GetAsync("Site.Name", default)).ReturnsAsync(Entry);

        (await _sut.Get("Site.Name")).ValueOf().Should().Be(Entry);
        (await _sut.Get("Nope")).Result.Should().BeOfType<NotFoundResult>();
    }

    [Fact]
    public async Task Upsert_IsAttributedToTheCaller()
    {
        var request = new UpsertConfigRequest("Site.Name", "COG", "General", "", false);
        _config.Setup(c => c.UpsertAsync(request, CallerId, default)).ReturnsAsync(Result<SystemConfigDto>.Success(Entry));

        (await _sut.Upsert(request)).ValueOf().Should().Be(Entry);
    }

    [Fact]
    public async Task Delete_IsAttributedToTheCaller_AndAnUnknownKeyIsNotFound()
    {
        _config.Setup(c => c.DeleteAsync("Site.Name", CallerId, default)).ReturnsAsync(Result<bool>.Success(true));
        _config.Setup(c => c.DeleteAsync("Nope", CallerId, default)).ReturnsAsync(Result<bool>.Failure("gone", "NOT_FOUND"));

        (await _sut.Delete("Site.Name")).Should().BeOfType<NoContentResult>();
        (await _sut.Delete("Nope")).Should().BeOfType<NotFoundResult>();
    }

    [Fact]
    public async Task AuditLogs_PassTheFilters()
    {
        var page = new AuditLogPagedResult(
            [new AuditLogDto(1, CallerId, "boss", "config.update", "SystemConfiguration", "Site.Name", "{}", "{}", "10.0.0.1",
                new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc))],
            1, 2, 10, 1);
        _config.Setup(c => c.GetAuditLogsAsync(2, 10, "config.update", CallerId, default)).ReturnsAsync(page);

        var result = await _sut.GetAuditLogs(2, 10, "config.update", CallerId);

        result.ValueOf().Should().BeEquivalentTo(page);
    }
}

public class CurrentCallerTests
{
    private static CurrentCaller For(ClaimsPrincipal? user)
    {
        var accessor = new HttpContextAccessor();
        if (user is not null) accessor.HttpContext = new DefaultHttpContext { User = user };
        return new CurrentCaller(accessor);
    }

    private static ClaimsPrincipal Signed(params Claim[] claims) => new(new ClaimsIdentity(claims, "Bearer"));

    [Fact]
    public void OutsideARequest_IsNobody()
    {
        var caller = For(null);

        caller.UserId.Should().Be(0);
        caller.IsAdmin.Should().BeFalse();
        caller.Permissions.Should().BeEmpty();
    }

    [Theory]
    [InlineData(ClaimTypes.NameIdentifier)]
    [InlineData("sub")]
    public void UserId_ComesFromTheSubjectEitherWayJwtBearerNamesIt(string claimType) =>
        For(Signed(new Claim(claimType, "17"))).UserId.Should().Be(17);

    [Fact]
    public void UserId_ThatIsNotANumber_IsZero() =>
        For(Signed(new Claim("sub", "service:betting"))).UserId.Should().Be(0);

    [Fact]
    public void AdminAndPermissions_ComeFromTheToken()
    {
        var caller = For(Signed(
            new Claim(ClaimTypes.Role, "Admin"),
            new Claim("permission", "Users.Manage"),
            new Claim("permission", "Roles.Manage")));

        caller.IsAdmin.Should().BeTrue();
        caller.Permissions.Should().BeEquivalentTo(["Users.Manage", "Roles.Manage"]);
        caller.Permissions.Contains("users.manage").Should().BeFalse("permission names are compared exactly");
    }

    [Fact]
    public void AnUnauthenticatedUser_IsNobody() =>
        For(new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "5")]))).UserId.Should().Be(0);
}
