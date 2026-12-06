using System.Net;
using System.Security.Claims;
using AdminService.Services.AuthService;
using Cog.ServiceDefaults.Security;
using FluentAssertions;
using Microsoft.AspNetCore.Http;

namespace AdminService.Tests.Unit;

public class ActingUserHandlerTests
{
    private static async Task<HttpRequestMessage> SendAsync(ClaimsPrincipal? user)
    {
        var accessor = new HttpContextAccessor { HttpContext = user is null ? null : new DefaultHttpContext { User = user } };
        var stub = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var client = new HttpClient(new ActingUserHandler(accessor) { InnerHandler = stub });

        await client.GetAsync("http://auth.test/api/roles");
        return stub.Requests.Single().Request;
    }

    [Fact]
    public async Task NamesTheSignedInAdministrator()
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("sub", "4"), new Claim("login_name", "alice"), new Claim("user_type", "Employee")], "Bearer"));

        var request = await SendAsync(user);

        request.Headers.GetValues(ActingUser.HeaderName).Should().Equal("alice");
    }

    [Fact]
    public async Task OutsideARequest_SendsNoHeader()
    {
        var request = await SendAsync(user: null);

        request.Headers.Contains(ActingUser.HeaderName).Should().BeFalse();
    }
}
