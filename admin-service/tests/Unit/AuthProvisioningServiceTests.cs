using System.Net;
using AdminService.Services;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace AdminService.Tests.Unit;

public class AuthProvisioningServiceTests
{
    private sealed class RecordingHandler(HttpStatusCode status) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];
        public List<string> Bodies { get; } = [];
        public Exception? Throw { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Throw is not null) throw Throw;
            Requests.Add(request);
            Bodies.Add(request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(ct));
            return new HttpResponseMessage(status) { Content = new StringContent("{}") };
        }
    }

    private static AuthProvisioningService CreateSut(HttpMessageHandler handler)
    {
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(AuthProvisioningService.HttpClientName))
            .Returns(new HttpClient(handler) { BaseAddress = new Uri("http://auth.test/") });
        return new AuthProvisioningService(factory.Object, NullLogger<AuthProvisioningService>.Instance);
    }

    [Fact]
    public async Task ProvisionUserAsync_PostsUserDirectly_WithoutAnyPasswordLogin()
    {
        var handler = new RecordingHandler(HttpStatusCode.Created);

        await CreateSut(handler).ProvisionUserAsync("jdoe", "S3cret!", "j@x.test", "High", ["Admin"]);

        handler.Requests.Should().ContainSingle("only the create call is made; the service token comes from the handler pipeline");
        handler.Requests[0].RequestUri!.AbsolutePath.Should().Be("/api/users");
        handler.Bodies[0].Should().Contain("\"loginName\":\"jdoe\"").And.Contain("\"userType\":\"Employee\"");
    }

    [Fact]
    public async Task ProvisionUserAsync_WhenAuthServiceRejects_DoesNotThrow()
    {
        var handler = new RecordingHandler(HttpStatusCode.Forbidden);

        var act = () => CreateSut(handler).ProvisionUserAsync("jdoe", "S3cret!", null, null, []);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task ProvisionUserAsync_WhenAuthServiceUnreachable_DoesNotThrow()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK) { Throw = new HttpRequestException("connection refused") };

        var act = () => CreateSut(handler).ProvisionUserAsync("jdoe", "S3cret!", null, null, []);

        await act.Should().NotThrowAsync();
    }
}
