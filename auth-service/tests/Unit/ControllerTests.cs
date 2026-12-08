using System.Net;
using System.Security.Claims;
using AuthService.Configuration;
using AuthService.Controllers;
using AuthService.Entities;
using AuthService.Models.Requests;
using AuthService.Models.Responses;
using AuthService.Services;
using Cog.Domain.Common;
using Cog.ServiceDefaults.Security;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace AuthService.Tests.Unit;

/// <summary>Builds signed-in callers and puts them on a controller.</summary>
internal static class Callers
{
    public static ClaimsPrincipal Person(int? userId, string login, string userType = "Employee", params string[] roles)
    {
        var claims = new List<Claim> { new(CogClaimTypes.LoginName, login), new(CogClaimTypes.UserType, userType) };
        if (userId is not null) claims.Add(new Claim(CogClaimTypes.Subject, userId.Value.ToString()));
        claims.AddRange(roles.Select(r => new Claim(ClaimTypes.Role, r)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer"));
    }

    public static ClaimsPrincipal Admin => Person(1, "boss", "Employee", RoleNames.Admin);
    public static ClaimsPrincipal Service(string name) => Person(null, name, "Service", CogRoles.Service);

    public static T On<T>(this T controller, ClaimsPrincipal user, string? actingUser = null, IPAddress? ip = null)
        where T : ControllerBase
    {
        var http = new DefaultHttpContext { User = user };
        http.Connection.RemoteIpAddress = ip;
        if (actingUser is not null) http.Request.Headers[ActingUser.HeaderName] = actingUser;
        controller.ControllerContext = new ControllerContext { HttpContext = http };
        return controller;
    }

    public static int? StatusOf(IActionResult result) => result switch
    {
        IStatusCodeActionResult { StatusCode: { } code } => code,
        _ => null,
    };
}

public class AuthControllerTests
{
    private readonly IAuthService _auth = Substitute.For<IAuthService>();
    private AuthController Controller(ClaimsPrincipal? user = null, IPAddress? ip = null) =>
        new AuthController(_auth, NullLogger<AuthController>.Instance).On(user ?? new ClaimsPrincipal(new ClaimsIdentity()), ip: ip);

    private static AuthTokenResponse Tokens() => new()
    {
        AccessToken = "a", RefreshToken = "r", UserId = 7, LoginName = "p7",
        UserType = "Agent", Roles = [], Permissions = [],
    };

    [Fact]
    public async Task Login_returns_the_tokens_and_passes_the_client_ip()
    {
        var tokens = Tokens();
        _auth.LoginAsync(Arg.Any<LoginRequest>(), "10.1.2.3", default).Returns(Result<AuthTokenResponse>.Success(tokens));

        var result = await Controller(ip: IPAddress.Parse("10.1.2.3")).Login(new LoginRequest { LoginName = "p7", Password = "x" }, default);

        result.Should().BeOfType<OkObjectResult>().Which.Value.Should().BeSameAs(tokens);
    }

    [Fact]
    public async Task Login_without_a_known_client_ip_passes_null()
    {
        _auth.LoginAsync(Arg.Any<LoginRequest>(), null, default).Returns(Result<AuthTokenResponse>.Success(Tokens()));

        var result = await Controller().Login(new LoginRequest { LoginName = "p7", Password = "x" }, default);

        result.Should().BeOfType<OkObjectResult>();
        await _auth.Received(1).LoginAsync(Arg.Any<LoginRequest>(), null, default);
    }

    [Fact]
    public async Task A_locked_account_is_429_not_401()
    {
        _auth.LoginAsync(default!, default, default).ReturnsForAnyArgs(
            Result<AuthTokenResponse>.Failure("Account locked", "ACCOUNT_LOCKED"));

        var result = await Controller().Login(new LoginRequest { LoginName = "p7", Password = "x" }, default);

        var problem = result.Should().BeOfType<ObjectResult>().Which;
        problem.StatusCode.Should().Be(StatusCodes.Status429TooManyRequests);
        problem.Value.Should().BeOfType<ProblemDetails>().Which.Detail.Should().Be("Account locked");
    }

    [Fact]
    public async Task Wrong_credentials_are_401_with_a_problem()
    {
        _auth.LoginAsync(default!, default, default).ReturnsForAnyArgs(
            Result<AuthTokenResponse>.Failure("Invalid credentials", "INVALID_CREDENTIALS"));

        var result = await Controller().Login(new LoginRequest { LoginName = "p7", Password = "x" }, default);

        result.Should().BeOfType<UnauthorizedObjectResult>().Which.Value.Should().BeOfType<ProblemDetails>()
            .Which.Detail.Should().Be("Invalid credentials");
    }

    [Fact]
    public async Task Refresh_returns_new_tokens_or_401()
    {
        _auth.RefreshAsync("good", "10.0.0.9", default).Returns(Result<AuthTokenResponse>.Success(Tokens()));
        _auth.RefreshAsync("stale", null, default).Returns(Result<AuthTokenResponse>.Failure("Refresh token is no longer valid", "TOKEN_EXPIRED"));

        (await Controller(ip: IPAddress.Parse("10.0.0.9")).Refresh(new RefreshTokenRequest { RefreshToken = "good" }, default))
            .Should().BeOfType<OkObjectResult>();
        (await Controller().Refresh(new RefreshTokenRequest { RefreshToken = "stale" }, default))
            .Should().BeOfType<UnauthorizedObjectResult>().Which.Value.Should().BeOfType<ProblemDetails>()
            .Which.Title.Should().Be("Token refresh failed");
    }

    [Fact]
    public async Task Logout_revokes_the_token_and_returns_204()
    {
        _auth.LogoutAsync("r1", default).Returns(Result.Success());

        (await Controller().Logout(new RefreshTokenRequest { RefreshToken = "r1" }, default)).Should().BeOfType<NoContentResult>();
        await _auth.Received(1).LogoutAsync("r1", default);
    }

    [Fact]
    public async Task Me_without_a_user_id_claim_is_401_and_never_reaches_the_service()
    {
        (await Controller(Callers.Service("AdminService")).GetCurrentUser(default)).Should().BeOfType<UnauthorizedResult>();
        await _auth.DidNotReceiveWithAnyArgs().GetCurrentUserAsync(default, default);
    }

    [Fact]
    public async Task Me_for_a_user_that_no_longer_exists_is_401()
    {
        _auth.GetCurrentUserAsync(42, default).Returns(Result<UserInfoResponse>.Failure("User not found", "NOT_FOUND"));

        (await Controller(Callers.Person(42, "gone")).GetCurrentUser(default)).Should().BeOfType<UnauthorizedResult>();
    }

    [Fact]
    public async Task Me_returns_the_profile()
    {
        var profile = new UserInfoResponse { Id = 42, LoginName = "p42" };
        _auth.GetCurrentUserAsync(42, default).Returns(Result<UserInfoResponse>.Success(profile));

        (await Controller(Callers.Person(42, "p42")).GetCurrentUser(default))
            .Should().BeOfType<OkObjectResult>().Which.Value.Should().BeSameAs(profile);
    }
}

public class RolesControllerTests
{
    private readonly IRoleService _roles = Substitute.For<IRoleService>();
    private static readonly RoleResponse Auditor = new(5, "Auditor", "Reads reports", true, false, [], 0);

    private RolesController Controller(ClaimsPrincipal? user = null, string? actingUser = null) =>
        new RolesController(_roles).On(user ?? Callers.Admin, actingUser);

    [Fact]
    public async Task Lists_roles_and_reads_one_or_404()
    {
        _roles.GetRolesAsync(default).Returns([Auditor]);
        _roles.GetRoleAsync(5, default).Returns(Result<RoleResponse>.Success(Auditor));
        _roles.GetRoleAsync(6, default).Returns(Result<RoleResponse>.Failure("Role not found", "NOT_FOUND"));

        (await Controller().GetRoles(default)).Should().BeOfType<OkObjectResult>()
            .Which.Value.Should().BeEquivalentTo(new[] { Auditor });
        (await Controller().GetRole(5, default)).Should().BeOfType<OkObjectResult>().Which.Value.Should().Be(Auditor);
        (await Controller().GetRole(6, default)).Should().BeOfType<NotFoundResult>();
    }

    [Fact]
    public async Task Create_returns_201_pointing_at_the_new_role_and_audits_the_admin()
    {
        _roles.CreateRoleAsync(Arg.Any<CreateRoleRequest>(), "boss", default).Returns(Result<RoleResponse>.Success(Auditor));

        var created = (await Controller().CreateRole(new CreateRoleRequest { Name = "Auditor" }, default))
            .Should().BeOfType<CreatedAtActionResult>().Which;

        created.ActionName.Should().Be(nameof(RolesController.GetRole));
        created.RouteValues!["id"].Should().Be(5);
    }

    [Fact]
    public async Task A_trusted_service_is_audited_as_the_acting_administrator()
    {
        _roles.DeleteRoleAsync(5, Arg.Any<string>(), default).Returns(Result.Success());

        await Controller(Callers.Service("AdminService"), actingUser: "alice").DeleteRole(5, default);

        await _roles.Received(1).DeleteRoleAsync(5, "alice via AdminService", default);
    }

    [Theory]
    [InlineData("NOT_FOUND", 404)]
    [InlineData("DUPLICATE_ROLE", 409)]
    [InlineData("SYSTEM_ROLE", 409)]
    [InlineData("ROLE_IN_USE", 409)]
    [InlineData("PERMISSION_NOT_FOUND", 400)]
    [InlineData(null, 400)]
    public async Task Failures_map_to_their_status(string? errorCode, int status)
    {
        var failure = Result<RoleResponse>.Failure("nope", errorCode);
        _roles.CreateRoleAsync(default!, default!, default).ReturnsForAnyArgs(failure);
        _roles.UpdateRoleAsync(default, default!, default!, default).ReturnsForAnyArgs(failure);
        _roles.DeleteRoleAsync(default, default!, default).ReturnsForAnyArgs(Result.Failure("nope", errorCode));

        var results = new[]
        {
            await Controller().CreateRole(new CreateRoleRequest { Name = "x" }, default),
            await Controller().UpdateRole(5, new UpdateRoleRequest(), default),
            await Controller().DeleteRole(5, default),
        };

        results.Select(Callers.StatusOf).Should().AllBeEquivalentTo(status);
        if (status == 409)
            results.Should().AllSatisfy(r => r.Should().BeOfType<ConflictObjectResult>()
                .Which.Value.Should().BeOfType<ProblemDetails>().Which.Detail.Should().Be(errorCode));
    }

    [Fact]
    public async Task Update_and_delete_succeed()
    {
        _roles.UpdateRoleAsync(5, Arg.Any<UpdateRoleRequest>(), "boss", default).Returns(Result<RoleResponse>.Success(Auditor));
        _roles.DeleteRoleAsync(5, "boss", default).Returns(Result.Success());

        (await Controller().UpdateRole(5, new UpdateRoleRequest(), default)).Should().BeOfType<OkObjectResult>();
        (await Controller().DeleteRole(5, default)).Should().BeOfType<NoContentResult>();
    }

    [Fact]
    public async Task Permissions_are_listed()
    {
        var reports = new PermissionResponse(1, PermissionNames.ReportsView, "Reports", null);
        _roles.GetPermissionsAsync(default).Returns([reports]);

        var result = await new PermissionsController(_roles).On(Callers.Admin).GetPermissions(default);

        result.Should().BeOfType<OkObjectResult>().Which.Value.Should().BeEquivalentTo(new[] { reports });
    }
}

public class UsersControllerTests
{
    private readonly IUserService _users = Substitute.For<IUserService>();
    private static readonly UserAdministrationAccess Access = new(new UserAdministrationOptions());
    private static readonly UserInfoResponse Someone = new() { Id = 9, LoginName = "p9" };
    private static readonly ClaimsPrincipal Master = Callers.Person(3, "master3", "Agent", RoleNames.MasterAgent);

    private UsersController Controller(ClaimsPrincipal user, string? actingUser = null) =>
        new UsersController(_users, Access).On(user, actingUser);

    [Fact]
    public async Task Administrators_list_everyone_and_master_agents_only_their_own()
    {
        var page = new PagedResult<UserInfoResponse> { Items = [Someone], TotalCount = 1, Page = 1, PageSize = 25 };
        _users.GetUsersAsync(default, default, default, default, default, default).ReturnsForAnyArgs(page);

        (await Controller(Callers.Admin).GetUsers(2, 10, "p", UserType.Employee)).Should().BeOfType<OkObjectResult>()
            .Which.Value.Should().BeSameAs(page);
        await Controller(Master).GetUsers();

        await _users.Received(1).GetUsersAsync(2, 10, "p", null, default, UserType.Employee);
        await _users.Received(1).GetUsersAsync(1, 25, null, "master3", default, null);
    }

    [Fact]
    public async Task Anyone_may_read_their_own_profile()
    {
        _users.GetUserByIdAsync(9, default).Returns(Result<UserInfoResponse>.Success(Someone));

        (await Controller(Callers.Person(9, "p9", "Agent")).GetUser(9, default)).Should().BeOfType<OkObjectResult>();
        await _users.DidNotReceiveWithAnyArgs().WasCreatedByAsync(default, default!, default);
    }

    [Fact]
    public async Task A_master_agent_reads_only_the_logins_it_created()
    {
        _users.GetUserByIdAsync(9, default).Returns(Result<UserInfoResponse>.Success(Someone));
        _users.WasCreatedByAsync(9, "master3", default).Returns(true);
        _users.WasCreatedByAsync(10, "master3", default).Returns(false);

        (await Controller(Master).GetUser(9, default)).Should().BeOfType<OkObjectResult>();
        (await Controller(Master).GetUser(10, default)).Should().BeOfType<ForbidResult>();
    }

    [Fact]
    public async Task Other_users_profiles_are_forbidden_to_a_plain_user()
    {
        (await Controller(Callers.Person(4, "p4", "Agent", RoleNames.Agent)).GetUser(9, default)).Should().BeOfType<ForbidResult>();
        await _users.DidNotReceiveWithAnyArgs().GetUserByIdAsync(default, default);
    }

    [Fact]
    public async Task An_unknown_user_is_404_for_an_administrator()
    {
        _users.GetUserByIdAsync(99, default).Returns(Result<UserInfoResponse>.Failure("User not found", "NOT_FOUND"));

        (await Controller(Callers.Admin).GetUser(99, default)).Should().BeOfType<NotFoundResult>();
    }

    [Fact]
    public async Task Create_returns_201_or_403_or_400()
    {
        var request = new CreateUserRequest { LoginName = "new1", Password = "x", UserType = UserType.Agent };
        _users.CreateUserAsync(request, Arg.Any<CogPrincipal>(), default, "boss").Returns(
            Result<UserInfoResponse>.Success(Someone),
            Result<UserInfoResponse>.Failure("Master agents may not grant Admin", "FORBIDDEN"),
            Result<UserInfoResponse>.Failure("Login name already exists", "DUPLICATE_LOGIN"));

        var created = await Controller(Callers.Admin).CreateUser(request, default);
        var forbidden = await Controller(Callers.Admin).CreateUser(request, default);
        var invalid = await Controller(Callers.Admin).CreateUser(request, default);

        created.Should().BeOfType<CreatedAtActionResult>().Which.RouteValues!["id"].Should().Be(9);
        forbidden.Should().BeOfType<ObjectResult>().Which.StatusCode.Should().Be(403);
        invalid.Should().BeOfType<BadRequestObjectResult>().Which.Value.Should().BeOfType<ProblemDetails>()
            .Which.Detail.Should().Be("DUPLICATE_LOGIN");
    }

    [Theory]
    [InlineData(null, 204)]
    [InlineData("NOT_FOUND", 404)]
    [InlineData("ROLE_NOT_FOUND", 404)]
    [InlineData("ROLE_INACTIVE", 400)]
    public async Task Assigning_a_role_maps_each_outcome(string? errorCode, int status)
    {
        _users.AssignRoleAsync(9, 4, "boss", default)
            .Returns(errorCode is null ? Result.Success() : Result.Failure("nope", errorCode));

        Callers.StatusOf(await Controller(Callers.Admin).AssignRole(9, 4, default)).Should().Be(status);
    }

    [Theory]
    [InlineData("NOT_FOUND", 404)]
    [InlineData("LAST_ADMIN", 409)]
    [InlineData("ROLE_NOT_FOUND", 400)]
    [InlineData(null, 400)]
    public async Task Management_failures_map_to_their_status(string? errorCode, int status)
    {
        var failure = Result.Failure("nope", errorCode);
        var userFailure = Result<UserInfoResponse>.Failure("nope", errorCode);
        _users.RemoveRoleAsync(default, default, default).ReturnsForAnyArgs(failure);
        _users.UpdateUserAsync(default, default!, default!, default).ReturnsForAnyArgs(userFailure);
        _users.SetRolesAsync(default, default!, default!, default).ReturnsForAnyArgs(userFailure);
        _users.ResetPasswordAsync(default, default!, default!, default).ReturnsForAnyArgs(failure);
        _users.DeactivateUserAsync(default, default).ReturnsForAnyArgs(failure);
        var controller = Controller(Callers.Admin);

        var results = new[]
        {
            await controller.RemoveRole(9, 4, default),
            await controller.UpdateUser(9, new UpdateUserRequest(), default),
            await controller.SetRoles(9, new SetRolesRequest { RoleIds = [4] }, default),
            await controller.ResetPassword(9, new ResetPasswordRequest { NewPassword = "x" }, default),
            await controller.DeactivateUser(9, default),
        };

        results.Select(Callers.StatusOf).Should().AllBeEquivalentTo(status);
    }

    [Fact]
    public async Task Management_successes_and_the_acting_user_in_the_audit_name()
    {
        _users.RemoveRoleAsync(9, 4, default).Returns(Result.Success());
        _users.UpdateUserAsync(9, Arg.Any<UpdateUserRequest>(), Arg.Any<string>(), default).Returns(Result<UserInfoResponse>.Success(Someone));
        _users.SetRolesAsync(9, Arg.Any<IReadOnlyList<int>>(), Arg.Any<string>(), default).Returns(Result<UserInfoResponse>.Success(Someone));
        _users.ResetPasswordAsync(9, Arg.Any<ResetPasswordRequest>(), Arg.Any<string>(), default).Returns(Result.Success());
        _users.DeactivateUserAsync(9, default).Returns(Result.Success());
        var controller = Controller(Callers.Service("AdminService"), actingUser: "alice");

        (await controller.RemoveRole(9, 4, default)).Should().BeOfType<NoContentResult>();
        (await controller.UpdateUser(9, new UpdateUserRequest(), default)).Should().BeOfType<OkObjectResult>();
        (await controller.SetRoles(9, new SetRolesRequest { RoleIds = [4] }, default)).Should().BeOfType<OkObjectResult>();
        (await controller.ResetPassword(9, new ResetPasswordRequest { NewPassword = "x" }, default)).Should().BeOfType<NoContentResult>();
        (await controller.DeactivateUser(9, default)).Should().BeOfType<NoContentResult>();

        await _users.Received(1).UpdateUserAsync(9, Arg.Any<UpdateUserRequest>(), "alice via AdminService", default);
        await _users.Received(1).ResetPasswordAsync(9, Arg.Any<ResetPasswordRequest>(), "alice via AdminService", default);
    }

    [Fact]
    public async Task An_administrator_role_assignment_ignores_an_acting_user_header()
    {
        _users.AssignRoleAsync(9, 4, Arg.Any<string>(), default).Returns(Result.Success());

        await Controller(Callers.Admin, actingUser: "mallory").AssignRole(9, 4, default);

        await _users.Received(1).AssignRoleAsync(9, 4, "boss", default);
    }

    private static readonly ChangePasswordRequest NewPassword = new() { CurrentPassword = "Old#Pass123", NewPassword = "New#Pass456" };

    [Fact]
    public async Task Users_change_their_own_password()
    {
        _users.ChangePasswordAsync(9, NewPassword, default).Returns(Result.Success());

        (await Controller(Callers.Person(9, "p9", "Agent")).ChangePassword(9, NewPassword, default)).Should().BeOfType<NoContentResult>();
    }

    [Fact]
    public async Task Changing_someone_elses_password_is_forbidden_unless_admin()
    {
        _users.ChangePasswordAsync(10, NewPassword, default).Returns(Result.Success());

        (await Controller(Callers.Person(9, "p9", "Agent")).ChangePassword(10, NewPassword, default)).Should().BeOfType<ForbidResult>();
        (await Controller(Callers.Admin).ChangePassword(10, NewPassword, default)).Should().BeOfType<NoContentResult>();
        await _users.Received(1).ChangePasswordAsync(10, NewPassword, default);
    }

    [Fact]
    public async Task A_caller_without_a_user_id_cannot_change_a_password()
    {
        (await Controller(Callers.Service("AdminService")).ChangePassword(9, NewPassword, default)).Should().BeOfType<UnauthorizedResult>();
        await _users.DidNotReceiveWithAnyArgs().ChangePasswordAsync(default, default!, default);
    }

    [Fact]
    public async Task A_wrong_current_password_is_400_with_the_error_code()
    {
        _users.ChangePasswordAsync(9, NewPassword, default).Returns(Result.Failure("Current password is incorrect", "INVALID_PASSWORD"));

        (await Controller(Callers.Person(9, "p9", "Agent")).ChangePassword(9, NewPassword, default))
            .Should().BeOfType<BadRequestObjectResult>().Which.Value.Should().BeOfType<ProblemDetails>()
            .Which.Detail.Should().Be("INVALID_PASSWORD");
    }
}
