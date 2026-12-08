using System.Net;
using AccountsService.Services;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AccountsService.Tests.Integration;

/// <summary>How the host is put together: Development-only Swagger and the named auth-service client.</summary>
[Collection("Accounts Integration")]
public class HostingIntegrationTests(AccountsApiFactory factory) : IAsyncLifetime
{
    public Task InitializeAsync() => factory.ResetDatabaseAsync();
    public Task DisposeAsync()    => Task.CompletedTask;

    [Fact]
    public async Task Swagger_IsServedInDevelopmentOnly()
    {
        // Development also applies migrations at start-up; the test database is already migrated.
        using var development = factory.WithWebHostBuilder(b => b.UseEnvironment("Development"));
        var devResponse  = await development.CreateClient().GetAsync("/swagger/v1/swagger.json");
        var testResponse = await factory.CreateClient().GetAsync("/swagger/v1/swagger.json");

        devResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var document = await devResponse.Content.ReadAsStringAsync();
        document.Should().Contain("COG Accounts Service").And.Contain("/api/agents").And.Contain("\"bearer\"");
        testResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public void AuthServiceClient_UsesTheConfiguredAddressAndAShortTimeout()
    {
        using var configured = factory.WithWebHostBuilder(b =>
            b.UseSetting("Services:AuthService:BaseUrl", "http://auth.internal:8080"));

        var client = configured.Services.GetRequiredService<IHttpClientFactory>().CreateClient(ServiceClientNames.AuthService);
        var fallback = factory.Services.GetRequiredService<IHttpClientFactory>().CreateClient(ServiceClientNames.AuthService);

        client.BaseAddress.Should().Be(new Uri("http://auth.internal:8080"));
        client.Timeout.Should().Be(TimeSpan.FromSeconds(15));
        fallback.BaseAddress.Should().NotBeNull();
    }
}
