using System.Net;
using System.Text.Json;
using AccountsService.Services;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace AccountsService.Tests.Unit;

public class AuthProvisioningServiceTests
{
    /// <summary>Answers every request with <see cref="Respond"/> and remembers what was sent.</summary>
    private sealed class StubHandler : HttpMessageHandler
    {
        public Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> Respond { get; set; } =
            (_, _) => new HttpResponseMessage(HttpStatusCode.Created);

        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            LastRequest = request;
            LastBody    = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            return Respond(request, ct);
        }
    }

    private readonly StubHandler             _handler = new();
    private readonly AuthProvisioningService _sut;

    public AuthProvisioningServiceTests()
    {
        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(ServiceClientNames.AuthService)
            .Returns(_ => new HttpClient(_handler) { BaseAddress = new Uri("http://auth.test") });
        _sut = new AuthProvisioningService(factory, NullLogger<AuthProvisioningService>.Instance);
    }

    [Fact]
    public async Task Provision_PostsAnAgentLoginWithItsRoleToAuthService()
    {
        await _sut.ProvisionAgentAsync("agent07", "Cog0123!", 7, "SubAgent");

        _handler.LastRequest!.Method.Should().Be(HttpMethod.Post);
        _handler.LastRequest.RequestUri!.AbsolutePath.Should().Be("/api/users");
        using var body = JsonDocument.Parse(_handler.LastBody!);
        body.RootElement.GetProperty("loginName").GetString().Should().Be("agent07");
        body.RootElement.GetProperty("password").GetString().Should().Be("Cog0123!");
        body.RootElement.GetProperty("userType").GetString().Should().Be("Agent");
        body.RootElement.GetProperty("domainEntityId").GetInt32().Should().Be(7);
        body.RootElement.GetProperty("roleNames").EnumerateArray().Select(r => r.GetString()).Should().Equal("SubAgent");
    }

    [Theory]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Provision_WhenAuthServiceRefuses_DoesNotThrow(HttpStatusCode status)
    {
        _handler.Respond = (_, _) => new HttpResponseMessage(status) { Content = new StringContent("{\"error\":\"no\"}") };

        var act = () => _sut.ProvisionAgentAsync("agent07", "pw", 7, "Agent");

        await act.Should().NotThrowAsync("the agent already exists locally; the login can be added by hand");
    }

    [Fact]
    public async Task Provision_WhenAuthServiceIsUnreachable_DoesNotThrow()
    {
        _handler.Respond = (_, _) => throw new HttpRequestException("connection refused");

        await _sut.Invoking(s => s.ProvisionAgentAsync("agent07", "pw", 7, "Agent")).Should().NotThrowAsync();
    }

    [Fact]
    public async Task Provision_WhenTheCallTimesOut_DoesNotThrow()
    {
        _handler.Respond = (_, _) => throw new TaskCanceledException("HttpClient.Timeout elapsed");

        await _sut.Invoking(s => s.ProvisionAgentAsync("agent07", "pw", 7, "Agent")).Should().NotThrowAsync();
    }

    [Fact]
    public async Task Provision_WhenTheCallerCancels_LetsTheCancellationThrough()
    {
        using var cts = new CancellationTokenSource();
        _handler.Respond = (_, _) =>
        {
            cts.Cancel();
            throw new TaskCanceledException("caller went away");
        };

        await _sut.Invoking(s => s.ProvisionAgentAsync("agent07", "pw", 7, "Agent", cts.Token))
            .Should().ThrowAsync<OperationCanceledException>();
    }
}
