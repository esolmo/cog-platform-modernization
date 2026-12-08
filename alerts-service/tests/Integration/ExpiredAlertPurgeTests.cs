using AlertsService.Data;
using AlertsService.Entities;
using AlertsService.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace AlertsService.Tests.Integration;

/// <summary>The purge on SQL Server: what it deletes, in batches, with the alerts' children.</summary>
[Collection("Alerts Integration")]
public class ExpiredAlertPurgeTests(AlertsApiFactory factory) : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2030, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private int _wager;

    public Task InitializeAsync() => factory.ResetDatabaseAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private ExpiredAlertPurgeWorker Worker(int retentionHours = 24, int batchSize = 1000) =>
        new(factory.Services.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new AlertPurgeOptions { RetentionHours = retentionHours, BatchSize = batchSize }),
            new FakeTimeProvider(Now), NullLogger<ExpiredAlertPurgeWorker>.Instance);

    private async Task<int> SeedAsync(DateTimeOffset expiresAt, bool withChildren = false)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AlertsDbContext>();
        var n = ++_wager;
        var ticket = new AlertTicket
        {
            WagerNumber = n, AgentId = 10, CustomerId = n, CustomerLoginName = $"c{n}", InetWagerNumber = $"I-{n}",
            WagerType = WagerType.Straight, AlertType = AlertType.Straight, Amount = 10m, Description = "d",
            InsertedAt = expiresAt.UtcDateTime.AddHours(-1), ExpiresAt = expiresAt.UtcDateTime,
        };
        if (withChildren)
        {
            ticket.Attributes.Add(new AlertAttribute { Name = "Line", Value = "-110" });
            ticket.Details.Add(new AlertDetail
            {
                Description = "Leg", SportKey = "NBAGAMEGAME",
                Attributes = [new AlertDetailAttribute { Name = "Team", Value = "Lakers" }],
            });
        }
        db.AlertTickets.Add(ticket);
        await db.SaveChangesAsync();
        return ticket.Id;
    }

    private async Task<(int[] Tickets, int Attributes, int Details, int DetailAttributes)> RemainingAsync()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AlertsDbContext>();
        return (await db.AlertTickets.OrderBy(t => t.Id).Select(t => t.Id).ToArrayAsync(),
            await db.Set<AlertAttribute>().CountAsync(),
            await db.Set<AlertDetail>().CountAsync(),
            await db.Set<AlertDetailAttribute>().CountAsync());
    }

    [Fact]
    public async Task DeletesOnlyAlertsPastTheRetention_WithTheirAttributesAndLegs()
    {
        var old = await SeedAsync(Now.AddHours(-25), withChildren: true);
        var recentlyExpired = await SeedAsync(Now.AddHours(-23), withChildren: true);
        var live = await SeedAsync(Now.AddHours(1));

        var deleted = await Worker().PurgeAsync(CancellationToken.None);

        deleted.Should().Be(1);
        var remaining = await RemainingAsync();
        remaining.Tickets.Should().Equal(recentlyExpired, live).And.NotContain(old);
        (remaining.Attributes, remaining.Details, remaining.DetailAttributes).Should().Be((1, 1, 1));
    }

    [Fact]
    public async Task ABacklogLargerThanABatch_IsDeletedInOnePurge()
    {
        for (var i = 0; i < 5; i++) await SeedAsync(Now.AddDays(-3));
        var live = await SeedAsync(Now.AddHours(1));

        (await Worker(batchSize: 2).PurgeAsync(CancellationToken.None)).Should().Be(5);

        (await RemainingAsync()).Tickets.Should().Equal(live);
    }

    [Fact]
    public async Task WithNoRetention_EverythingExpiredGoes_AndNothingElse()
    {
        await SeedAsync(Now.AddMinutes(-1));
        var live = await SeedAsync(Now.AddMinutes(1));

        (await Worker(retentionHours: 0).PurgeAsync(CancellationToken.None)).Should().Be(1);
        (await Worker(retentionHours: -5).PurgeAsync(CancellationToken.None)).Should().Be(0);

        (await RemainingAsync()).Tickets.Should().Equal(live);
    }

    [Fact]
    public async Task NothingToPurge_DeletesNothing()
    {
        await SeedAsync(Now.AddHours(1));

        (await Worker(batchSize: 0).PurgeAsync(CancellationToken.None)).Should().Be(0);
    }
}
