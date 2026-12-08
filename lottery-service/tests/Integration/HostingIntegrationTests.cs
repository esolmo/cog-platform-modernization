using System.Net;
using FluentAssertions;
using LotteryService.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace LotteryService.Tests.Integration;

/// <summary>
/// How the host starts: Development-only Swagger and migrations (including a database whose tables
/// were created by the earlier hand-written T-SQL scripts), a failed migration, and CORS.
/// </summary>
[Collection("Lottery Integration")]
public class HostingIntegrationTests(LotteryApiFactory factory) : IAsyncLifetime
{
    public Task InitializeAsync() => factory.ResetDatabaseAsync();
    public Task DisposeAsync()    => Task.CompletedTask;

    [Fact]
    public async Task Swagger_IsServedInDevelopmentOnly()
    {
        using var development = factory.WithWebHostBuilder(b => b.UseEnvironment("Development"));

        var devResponse = await development.CreateClient().GetAsync("/swagger/v1/swagger.json");

        devResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        (await devResponse.Content.ReadAsStringAsync()).Should().Contain("Lottery Service").And.Contain("/api/lottery/tickets");
        (await factory.CreateClient().GetAsync("/swagger/v1/swagger.json")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ADatabaseBuiltByTheSqlScripts_IsAdoptedAtInitialCreate_ThenMigratedForward()
    {
        // Tables as the earlier hand-written T-SQL scripts left them: InitialCreate's schema, no EF history.
        var initialCreate = await InDb(db => Task.FromResult(db.Database.GetMigrations().First()));
        initialCreate.Should().EndWith("_InitialCreate");
        await factory.MigrateToAsync(initialCreate);
        await InDb(db => db.Database.ExecuteSqlRawAsync("DROP TABLE [__EFMigrationsHistory]"));

        using var development = factory.WithWebHostBuilder(b => b.UseEnvironment("Development"));
        (await development.CreateClient().GetAsync("/health/live")).StatusCode.Should().Be(HttpStatusCode.OK);

        await InDb(async db =>
        {
            (await db.Database.GetAppliedMigrationsAsync()).Should().Equal(db.Database.GetMigrations());
            (await db.Database.GetPendingMigrationsAsync()).Should().BeEmpty();
            return 0;
        });
    }

    [Fact]
    public async Task AFailedStartUpMigration_DoesNotStopTheService()
    {
        const string unreachable = "Server=127.0.0.1,1;Database=LotteryUnreachable;User Id=sa;Password=unused;Connect Timeout=1;TrustServerCertificate=True";
        using var development = factory.WithWebHostBuilder(b => b
            .UseEnvironment("Development")
            .UseSetting("ConnectionStrings:DefaultConnection", unreachable)
            .ConfigureTestServices(s =>
            {
                s.RemoveAll<DbContextOptions<LotteryDbContext>>();
                s.AddDbContext<LotteryDbContext>(o => o.UseSqlServer(unreachable));
            }));

        (await development.CreateClient().GetAsync("/health/live")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Cors_AllowsOnlyTheConfiguredOrigins_AndNoneByDefault()
    {
        using var configured = factory.WithWebHostBuilder(b => b.UseSetting("AllowedOrigins:0", "https://lottery.example.test"));

        var allowed = await Preflight(configured.CreateClient(), "https://lottery.example.test");
        var refused = await Preflight(configured.CreateClient(), "https://evil.example.test");
        var byDefault = await Preflight(factory.CreateClient(), "https://lottery.example.test");

        allowed.Headers.GetValues("Access-Control-Allow-Origin").Should().Equal("https://lottery.example.test");
        refused.Headers.Contains("Access-Control-Allow-Origin").Should().BeFalse();
        byDefault.Headers.Contains("Access-Control-Allow-Origin").Should().BeFalse();
    }

    private async Task<T> InDb<T>(Func<LotteryDbContext, Task<T>> action)
    {
        using var scope = factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<LotteryDbContext>());
    }

    private static Task<HttpResponseMessage> Preflight(HttpClient client, string origin)
    {
        var request = new HttpRequestMessage(HttpMethod.Options, "/api/lottery/games");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "GET");
        return client.SendAsync(request);
    }
}
