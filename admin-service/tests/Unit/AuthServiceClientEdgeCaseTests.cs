using System.Net;
using System.Text;
using System.Text.Json;
using AdminService.Services.AuthService;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;

namespace AdminService.Tests.Unit;

/// <summary>Every call's route and verb, and how each kind of answer from auth-service is reported.</summary>
public class AuthServiceClientEdgeCaseTests
{
    private const string RoleJson = """
        {"id":5,"name":"Desk","description":null,"isActive":true,"isSystemRole":false,
         "permissions":[{"id":8,"name":"Accounts.Read","category":"Accounts","description":null}],"userCount":0}
        """;

    private const string UserJson = """
        {"id":7,"loginName":"jsmith","email":null,"firstName":null,"lastName":null,"userType":"Employee",
         "isActive":true,"maxLevel":null,"createdAt":"2026-12-01T00:00:00Z","lastLoginAt":null,"roles":["Desk"]}
        """;

    private static (AuthServiceClient Client, StubHandler Handler) Create(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var handler = new StubHandler(respond);
        return (new AuthServiceClient(StubHandler.FactoryFor(handler), NullLogger<AuthServiceClient>.Instance), handler);
    }

    private static HttpResponseMessage Text(HttpStatusCode status, string body, string mediaType = "application/problem+json") =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, mediaType) };

    [Fact]
    public async Task EveryCall_UsesItsRouteAndVerb()
    {
        var (client, handler) = Create(request => request.RequestUri!.AbsolutePath switch
        {
            "/api/permissions"                            => StubHandler.Json(HttpStatusCode.OK, """[{"id":8,"name":"Accounts.Read","category":"Accounts"}]"""),
            "/api/roles" when request.Method == HttpMethod.Get => StubHandler.Json(HttpStatusCode.OK, $"[{RoleJson}]"),
            var path when path.StartsWith("/api/roles")   => request.Method == HttpMethod.Delete
                ? new HttpResponseMessage(HttpStatusCode.NoContent)
                : StubHandler.Json(HttpStatusCode.OK, RoleJson),
            "/api/users/7/roles"                          => StubHandler.Json(HttpStatusCode.OK, UserJson),
            _                                             => new HttpResponseMessage(HttpStatusCode.NoContent),
        });

        (await client.GetRolesAsync()).Value!.Single().Name.Should().Be("Desk");
        (await client.GetRoleAsync(5)).Value!.Permissions.Single().Name.Should().Be("Accounts.Read");
        (await client.GetPermissionsAsync()).Value!.Single().Category.Should().Be("Accounts");
        (await client.CreateRoleAsync(new AuthCreateRole("Desk", null, [8]))).IsSuccess.Should().BeTrue();
        (await client.UpdateRoleAsync(5, new AuthUpdateRole("d", false, [8]))).IsSuccess.Should().BeTrue();
        (await client.DeleteRoleAsync(5)).Value.Should().BeTrue();
        (await client.SetRolesAsync(7, [5])).Value!.Roles.Should().Equal("Desk");
        (await client.ResetPasswordAsync(7, "Secret123!")).Value.Should().BeTrue();
        (await client.DeactivateUserAsync(7)).Value.Should().BeTrue();

        handler.Requests.Select(r => $"{r.Method} {r.PathAndQuery}").Should().Equal(
            "GET /api/roles", "GET /api/roles/5", "GET /api/permissions", "POST /api/roles", "PUT /api/roles/5",
            "DELETE /api/roles/5", "PUT /api/users/7/roles", "POST /api/users/7/reset-password", "DELETE /api/users/7");

        using var setRoles = JsonDocument.Parse(handler.Requests[6].Body!);
        setRoles.RootElement.GetProperty("roleIds").EnumerateArray().Select(e => e.GetInt32()).Should().Equal(5);
        using var reset = JsonDocument.Parse(handler.Requests[7].Body!);
        reset.RootElement.GetProperty("newPassword").GetString().Should().Be("Secret123!");
        using var update = JsonDocument.Parse(handler.Requests[4].Body!);
        update.RootElement.GetProperty("isActive").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task ASuccessWithANullBody_IsReportedAsUnavailable()
    {
        var (client, _) = Create(_ => StubHandler.Json(HttpStatusCode.OK, "null"));

        (await client.GetRoleAsync(5)).ErrorCode.Should().Be(AuthErrorCodes.Unavailable);
    }

    [Fact]
    public async Task ASuccessWithMalformedJson_IsReportedAsUnavailable()
    {
        var (client, _) = Create(_ => StubHandler.Json(HttpStatusCode.OK, "{not json"));

        (await client.GetRoleAsync(5)).ErrorCode.Should().Be(AuthErrorCodes.Unavailable);
    }

    [Fact]
    public async Task AConflictWithoutACode_IsAGenericConflict()
    {
        var (client, _) = Create(_ => Text(HttpStatusCode.Conflict, """{"title":"Already exists."}"""));

        var result = await client.CreateRoleAsync(new AuthCreateRole("Desk", null, []));

        result.ErrorCode.Should().Be("CONFLICT");
        result.Error.Should().Be("Already exists.");
    }

    [Fact]
    public async Task AConflictWithACode_PassesTheCodeThrough()
    {
        var (client, _) = Create(_ => Text(HttpStatusCode.Conflict, """{"title":"Role exists.","detail":"DUPLICATE_ROLE"}"""));

        (await client.CreateRoleAsync(new AuthCreateRole("Desk", null, []))).ErrorCode.Should().Be("DUPLICATE_ROLE");
    }

    [Fact]
    public async Task ABadRequestWhoseDetailIsProseNotACode_IsAnInvalidRequest()
    {
        var (client, _) = Create(_ => Text(HttpStatusCode.BadRequest, """{"detail":"The name is too long."}"""));

        var result = await client.CreateRoleAsync(new AuthCreateRole("Desk", null, []));

        result.ErrorCode.Should().Be(AuthErrorCodes.InvalidRequest);
        result.Error.Should().Be("The request was rejected.");
    }

    [Theory]
    [InlineData("")]
    [InlineData("[1,2]")]
    [InlineData("<html>bad gateway</html>")]
    [InlineData("""{"errors":"not an object"}""")]
    [InlineData("""{"errors":{"Name":"not an array"}}""")]
    public async Task ARefusalWithAnUnexpectedBody_StillMapsByStatus(string body)
    {
        var (client, _) = Create(_ => Text(HttpStatusCode.BadRequest, body));

        var result = await client.CreateRoleAsync(new AuthCreateRole("Desk", null, []));

        result.ErrorCode.Should().Be(AuthErrorCodes.InvalidRequest);
        result.Error.Should().Be("The request was rejected.");
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task AuthServiceRefusingAdminServiceItself_IsRejected(HttpStatusCode status)
    {
        var (client, _) = Create(_ => new HttpResponseMessage(status));

        (await client.GetRolesAsync()).ErrorCode.Should().Be(AuthErrorCodes.Rejected);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task OtherStatuses_AreUnavailable(HttpStatusCode status)
    {
        var (client, _) = Create(_ => new HttpResponseMessage(status));

        (await client.DeleteRoleAsync(5)).ErrorCode.Should().Be(AuthErrorCodes.Unavailable);
    }
}
