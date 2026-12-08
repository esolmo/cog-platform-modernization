using System.Net;
using AdminService.Data;
using AdminService.Services.AuthService;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AdminService.Tests.Integration;

/// <summary>How the host is put together: Development-only Swagger and start-up migrations, CORS and the auth-service client.</summary>
[Collection("Admin Integration")]
public class HostingIntegrationTests(AdminApiFactory factory)
{
    [Fact]
    public async Task Swagger_IsServedInDevelopmentOnly()
    {
        // Development also migrates at start-up; the test database is brought up to date, which the other tests expect anyway.
        using var development = factory.WithWebHostBuilder(b => b.UseEnvironment("Development"));
        var devResponse  = await development.CreateClient().GetAsync("/swagger/v1/swagger.json");
        var testResponse = await factory.CreateClient().GetAsync("/swagger/v1/swagger.json");

        devResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var document = await devResponse.Content.ReadAsStringAsync();
        document.Should().Contain("COG Admin Service").And.Contain("/api/Roles").And.Contain("\"bearer\"");
        testResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task AFailedStartUpMigration_DoesNotStopTheService()
    {
        // Nothing listens on port 1, so the migration fails fast and is logged; the process stays up.
        const string unreachable = "Server=127.0.0.1,1;Database=AdminUnreachable;User Id=sa;Password=unused;Connect Timeout=1;TrustServerCertificate=True";
        using var development = factory.WithWebHostBuilder(b => b
            .UseEnvironment("Development")
            .UseSetting("ConnectionStrings:DefaultConnection", unreachable)
            .ConfigureTestServices(services =>
            {
                services.RemoveAll<DbContextOptions<AdminDbContext>>();
                services.AddDbContext<AdminDbContext>(o => o.UseSqlServer(unreachable));
            }));

        var live = await development.CreateClient().GetAsync("/health/live");

        live.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Cors_AllowsOnlyTheConfiguredOrigins()
    {
        using var configured = factory.WithWebHostBuilder(b => b.UseSetting("AllowedOrigins:0", "https://admin.example.test"));
        var client = configured.CreateClient();

        var allowed = await Preflight(client, "https://admin.example.test");
        var refused = await Preflight(client, "https://evil.example.test");

        allowed.Headers.GetValues("Access-Control-Allow-Origin").Should().Equal("https://admin.example.test");
        allowed.Headers.GetValues("Access-Control-Allow-Credentials").Should().Equal("true");
        refused.Headers.Contains("Access-Control-Allow-Origin").Should().BeFalse();
    }

    [Fact]
    public void AuthServiceClient_UsesTheConfiguredAddressAndAShortTimeout()
    {
        using var configured = factory.WithWebHostBuilder(b =>
            b.UseSetting("Services:AuthService:BaseUrl", "http://auth.internal:8080"));

        var client = configured.Services.GetRequiredService<IHttpClientFactory>().CreateClient(AuthServiceClient.HttpClientName);

        client.BaseAddress.Should().Be(new Uri("http://auth.internal:8080"));
        client.Timeout.Should().Be(TimeSpan.FromSeconds(15));
    }

    private static Task<HttpResponseMessage> Preflight(HttpClient client, string origin)
    {
        var request = new HttpRequestMessage(HttpMethod.Options, "/api/roles");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "GET");
        return client.SendAsync(request);
    }
}
