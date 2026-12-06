using System.Net;
using System.Text.Json;
using AdminService.Services.AuthService;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;

namespace AdminService.Tests.Unit;

public class AuthServiceClientTests
{
    private const string UserJson = """
        {"id":7,"loginName":"jsmith","email":"j@cog.test","firstName":"John","lastName":"Smith","userType":"Employee",
         "isActive":true,"maxLevel":"Manager","createdAt":"2026-12-01T00:00:00Z","lastLoginAt":null,
         "roles":["Cashier"],"permissions":["Accounts.Read"]}
        """;

    private static (AuthServiceClient Client, StubHandler Handler) Create(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var handler = new StubHandler(respond);
        return (new AuthServiceClient(StubHandler.FactoryFor(handler), NullLogger<AuthServiceClient>.Instance), handler);
    }

    [Fact]
    public async Task StaffList_AsksForEmployeesOnly_AndEscapesTheSearch()
    {
        var (client, handler) = Create(_ => StubHandler.Json(HttpStatusCode.OK,
            $$"""{"items":[{{UserJson}}],"totalCount":1,"page":2,"pageSize":10}"""));

        var result = await client.GetStaffUsersAsync(2, 10, " a&b ");

        result.IsSuccess.Should().BeTrue();
        result.Value!.Items.Single().LoginName.Should().Be("jsmith");
        handler.Requests.Single().PathAndQuery.Should().Be("/api/users?userType=Employee&page=2&pageSize=10&search=a%26b");
    }

    [Fact]
    public async Task CreateUser_SendsAnEmployeeLogin()
    {
        var (client, handler) = Create(_ => StubHandler.Json(HttpStatusCode.Created, UserJson));

        var result = await client.CreateUserAsync(new AuthCreateUser("jsmith", "P@ssw0rd1", "j@cog.test", "John", "Smith", "Manager", [9]));

        result.Value!.Id.Should().Be(7);
        var sent = JsonDocument.Parse(handler.Requests.Single().Body!).RootElement;
        sent.GetProperty("loginName").GetString().Should().Be("jsmith");
        sent.GetProperty("userType").GetString().Should().Be("Employee");
        sent.GetProperty("maxLevel").GetString().Should().Be("Manager");
        sent.GetProperty("roleIds").EnumerateArray().Select(e => e.GetInt32()).Should().Equal(9);
    }

    [Fact]
    public async Task NoContent_IsSuccess()
    {
        var (client, _) = Create(_ => new HttpResponseMessage(HttpStatusCode.NoContent));

        (await client.DeactivateUserAsync(7)).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task NotFound_MapsToNotFound()
    {
        var (client, _) = Create(_ => new HttpResponseMessage(HttpStatusCode.NotFound));

        (await client.GetUserAsync(99)).ErrorCode.Should().Be(AuthErrorCodes.NotFound);
    }

    [Theory]
    [InlineData(HttpStatusCode.Conflict, "LAST_ADMIN")]
    [InlineData(HttpStatusCode.Conflict, "ROLE_IN_USE")]
    [InlineData(HttpStatusCode.BadRequest, "DUPLICATE_LOGIN")]
    public async Task AuthServiceErrorCodes_PassThrough(HttpStatusCode status, string code)
    {
        var (client, _) = Create(_ => StubHandler.Json(status, $$"""{"title":"Nope","detail":"{{code}}","status":{{(int)status}}}"""));

        var result = await client.UpdateUserAsync(7, new AuthUpdateUser(null, null, null, null, true, []));

        result.ErrorCode.Should().Be(code);
        result.Error.Should().Be("Nope");
    }

    [Fact]
    public async Task ValidationProblem_ListsTheMessages()
    {
        var (client, _) = Create(_ => StubHandler.Json(HttpStatusCode.BadRequest,
            """{"title":"One or more validation errors occurred.","errors":{"Password":["Too short."],"Email":["Bad email."]}}"""));

        var result = await client.CreateUserAsync(new AuthCreateUser("x", "y", null, null, null, null, []));

        result.ErrorCode.Should().Be(AuthErrorCodes.InvalidRequest);
        result.Error.Should().Contain("Too short.").And.Contain("Bad email.");
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Refused_MapsToRejected(HttpStatusCode status)
    {
        var (client, _) = Create(_ => new HttpResponseMessage(status));

        (await client.GetRolesAsync()).ErrorCode.Should().Be(AuthErrorCodes.Rejected);
    }

    [Fact]
    public async Task ServerError_MapsToUnavailable()
    {
        var (client, _) = Create(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));

        (await client.GetRolesAsync()).ErrorCode.Should().Be(AuthErrorCodes.Unavailable);
    }

    [Fact]
    public async Task Unreachable_MapsToUnavailable()
    {
        var (client, _) = Create(_ => throw new HttpRequestException("connection refused"));

        (await client.GetPermissionsAsync()).ErrorCode.Should().Be(AuthErrorCodes.Unavailable);
    }

    [Fact]
    public async Task Timeout_MapsToUnavailable()
    {
        var (client, _) = Create(_ => throw new TaskCanceledException("timeout"));

        (await client.GetPermissionsAsync()).ErrorCode.Should().Be(AuthErrorCodes.Unavailable);
    }

    [Fact]
    public async Task CallerCancellation_IsNotSwallowed()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var (client, _) = Create(_ => throw new TaskCanceledException());

        var act = () => client.GetPermissionsAsync(cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }
}
