using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using CasinoService.Data;
using CasinoService.Entities;
using CasinoService.Services;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace CasinoService.Tests.Integration;

/// <summary>
/// How the host starts and reports its health (Development-only Swagger and migrations, a failed
/// migration, readiness), and what only a real SQL Server can show: the schema matches the model and
/// transfers that start together do not collide.
/// </summary>
[Collection("Casino Integration")]
public class HostingIntegrationTests(CasinoApiFactory factory) : IAsyncLifetime
{
    private const string Unreachable =
        "Server=127.0.0.1,1;Database=CasinoUnreachable;User Id=sa;Password=unused;Connect Timeout=1;TrustServerCertificate=True";

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        factory.Dealer.Reset();
        factory.Accounts.Reset();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    /// <summary>The app with its database pointed at a port nothing listens on.</summary>
    private WebApplicationFactory<Program> WithUnreachableDatabase(string environment) =>
        factory.WithWebHostBuilder(b => b
            .UseEnvironment(environment)
            .UseSetting("ConnectionStrings:DefaultConnection", Unreachable)
            .ConfigureTestServices(s =>
            {
                s.RemoveAll<DbContextOptions<CasinoDbContext>>();
                s.AddDbContext<CasinoDbContext>(o => o.UseSqlServer(Unreachable));
            }));

    [Fact]
    public async Task Swagger_IsServedInDevelopmentOnly()
    {
        using var development = factory.WithWebHostBuilder(b => b.UseEnvironment("Development"));

        var devResponse = await development.CreateClient().GetAsync("/swagger/v1/swagger.json");

        devResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        (await devResponse.Content.ReadAsStringAsync()).Should().Contain("COG Casino Service").And.Contain("/api/Casino/deposit");
        (await factory.CreateClient().GetAsync("/swagger/v1/swagger.json")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task AFailedStartUpMigration_DoesNotStopTheService()
    {
        using var development = WithUnreachableDatabase("Development");

        (await development.CreateClient().GetAsync("/health/live")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Readiness_FollowsTheDatabase()
    {
        using var down = WithUnreachableDatabase("Testing");

        (await factory.CreateClient().GetAsync("/health/ready")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await down.CreateClient().GetAsync("/health/ready")).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await down.CreateClient().GetAsync("/health/live")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task TheMigratedSchema_MatchesTheModel()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CasinoDbContext>();

        (await db.Database.GetPendingMigrationsAsync()).Should().BeEmpty();
        db.Database.HasPendingModelChanges().Should().BeFalse();
    }

    [Fact]
    public async Task ATransferStartedWhileAnotherIsStillUnnumbered_DoesNotCollide()
    {
        // Every transfer is saved first with DocumentNumber 0 and numbered in a second save; leave one
        // in that state, as a transfer starting at the same moment would be.
        await factory.SeedPlayerAsync("1001", "Tester", "ext-1");
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CasinoDbContext>();
            var player = await db.CasinoPlayers.SingleAsync();
            db.CasinoTransactions.Add(new CasinoTransaction { CasinoPlayerId = player.Id, Amount = 1m });
            await db.SaveChangesAsync();
        }
        factory.ConfigureSuccessfulTransfer(available: 500m, remainingCasinoBalance: 25m);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.GenerateTestJwt("1001"));

        var response = await client.PostAsJsonAsync("/api/casino/deposit", new { Amount = 25m });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var latest = await factory.GetLatestTransactionAsync("1001");
        latest!.Status.Should().Be(CasinoTransactionStatus.Completed);
        latest.DocumentNumber.Should().Be(latest.Id);
        latest.Player.CustomerId.Should().Be("1001");
    }

    [Fact]
    public void TheLiveDealerClient_GivesUpAfter30Seconds()
    {
        var httpClients = factory.Services.GetRequiredService<IHttpClientFactory>();

        httpClients.CreateClient(nameof(ILiveDealerClient)).Timeout.Should().Be(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task NumberedTransfers_StillCannotShareADocumentNumber()
    {
        await factory.SeedPlayerAsync("1001", "Tester", "ext-1");
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CasinoDbContext>();
        var player = await db.CasinoPlayers.SingleAsync();
        db.CasinoTransactions.AddRange(
            new CasinoTransaction { CasinoPlayerId = player.Id, Amount = 1m, DocumentNumber = 42 },
            new CasinoTransaction { CasinoPlayerId = player.Id, Amount = 2m, DocumentNumber = 42 });

        var act = () => db.SaveChangesAsync();

        await act.Should().ThrowAsync<DbUpdateException>();
    }
}
