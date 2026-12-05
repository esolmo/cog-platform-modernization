using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BettingService.Data;
using BettingService.Migrations;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BettingService.Tests.Integration;

/// <summary>
/// Review finding #20, phase 2: betting-service stores accounts-service ids and asks
/// accounts-service's directory which agents a caller reaches. Directory tree used here:
/// master 2 → sub-agent 3 (customer 50), and an unrelated agent 9.
/// </summary>
[Collection("Betting Integration")]
public class AgentVisibilityIntegrationTests(BettingApiFactory factory) : IAsyncLifetime
{
    private const int MasterAgentId = 2;
    private const int SubAgentId = 3;
    private const int UnrelatedAgentId = 9;
    private const int CustomerId = 50;

    private HttpClient _admin = null!;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        factory.Directory
            .AddAgent(MasterAgentId)
            .AddAgent(SubAgentId, MasterAgentId)
            .AddAgent(UnrelatedAgentId)
            .AddCustomer(CustomerId, "cust50", SubAgentId);
        _admin = Client(factory.GenerateTestJwt());
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private HttpClient Client(string token)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private async Task<int> PlaceWagerAsync()
    {
        var (_, periodId) = await factory.SeedGameAsync();
        var response = await _admin.PostAsJsonAsync("/api/wagers", new
        {
            CustomerId, WagerType = 1, RiskAmount = 25m,
            Items = new[] { new { GamePeriodId = periodId, ItemType = 1, Side = 1 } }
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<IdResponse>())!.Id;
    }

    [Fact]
    public async Task Wager_StoresAccountsIds_AndLoginSnapshot()
    {
        var id = await PlaceWagerAsync();

        var wager = await _admin.GetFromJsonAsync<WagerView>($"/api/wagers/{id}");

        wager!.CustomerId.Should().Be(CustomerId);
        wager.CustomerLoginName.Should().Be("cust50");
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BettingDbContext>();
        (await db.Wagers.Where(w => w.Id == id).Select(w => w.AgentId).SingleAsync())
            .Should().Be(SubAgentId, "the wager records the customer's agent at placement");
    }

    [Theory]
    [InlineData(MasterAgentId, HttpStatusCode.OK)]
    [InlineData(SubAgentId, HttpStatusCode.OK)]
    [InlineData(UnrelatedAgentId, HttpStatusCode.NotFound)]
    public async Task Agent_SeesWagersOfItsAccountsSubtreeOnly(int agentId, HttpStatusCode expected)
    {
        var id = await PlaceWagerAsync();

        var response = await Client(factory.GenerateAgentJwt($"agent{agentId}", agentId)).GetAsync($"/api/wagers/{id}");

        response.StatusCode.Should().Be(expected);
    }

    [Fact]
    public async Task Agent_UnknownToAccounts_SeesNothing()
    {
        var id = await PlaceWagerAsync();

        var response = await Client(factory.GenerateAgentJwt("ghost", 777)).GetAsync($"/api/wagers/{id}");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task DirectoryDown_AgentRead_Returns503()
    {
        var id = await PlaceWagerAsync();
        factory.Directory.Available = false;

        var response = await Client(factory.GenerateAgentJwt("agent2", MasterAgentId)).GetAsync($"/api/wagers/{id}");

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable, "an outage must not look like a missing wager");
    }

    [Fact]
    public async Task DirectoryDown_PlacingAWager_Returns503()
    {
        var (_, periodId) = await factory.SeedGameAsync();
        factory.Directory.Available = false;
        var holdsBefore = factory.Ledger.Holds.Count;

        var response = await _admin.PostAsJsonAsync("/api/wagers", new
        {
            CustomerId, WagerType = 1, RiskAmount = 25m,
            Items = new[] { new { GamePeriodId = periodId, ItemType = 1, Side = 1 } }
        });

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        factory.Ledger.Holds.Should().HaveCount(holdsBefore, "no funds are held when the customer cannot be checked");
    }

    [Fact]
    public async Task DirectoryDown_AdminRead_StillWorks()
    {
        var id = await PlaceWagerAsync();
        factory.Directory.Available = false;

        (await _admin.GetAsync($"/api/wagers/{id}")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // ── Migration guard ───────────────────────────────────────────────────────────

    private const string InitialCreateId = "20260409120000_InitialCreate";

    private BettingDbContext NewGuardDatabase() =>
        new(new DbContextOptionsBuilder<BettingDbContext>()
            .UseSqlServer(factory.GetConnectionString("BettingGuardTest"))
            // Same as the service: the snapshot has known drift (see README, follow-ups).
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options);

    /// <summary>A database on the pre-phase-2 schema holding one wager with betting-service ids.</summary>
    private static async Task SeedOldSchemaAsync(BettingDbContext db)
    {
        await db.Database.EnsureDeletedAsync();
        await db.GetService<IMigrator>().MigrateAsync(InitialCreateId);
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO [Agents] (LoginName, PasswordHash, Name, AgentType, CreatedAt) VALUES ('old-agent', 'x', 'Old', 2, SYSUTCDATETIME());
            INSERT INTO [Customers] (LoginName, PasswordHash, FirstName, LastName, AgentId, Status, IsVip, CreatedAt)
                VALUES ('old-cust', 'x', 'Old', 'Customer', SCOPE_IDENTITY(), 1, 0, SYSUTCDATETIME());
            INSERT INTO [Wagers] (CustomerId, AgentId, WagerType, Status, RiskAmount, WinAmount, CreatedAt)
                SELECT Id, AgentId, 1, 1, 10, 9.09, SYSUTCDATETIME() FROM [Customers] WHERE LoginName = 'old-cust';
            """);
    }

    private static HostingEnvironment Environment(string name) => new() { EnvironmentName = name };

    [Fact]
    public async Task MigrationGuard_OutsideDevelopment_RefusesToDropOldWagers()
    {
        await using var db = NewGuardDatabase();
        await SeedOldSchemaAsync(db);

        var act = () => AccountsIdsMigrationGuard.PrepareAsync(db, Environment("Production"), NullLogger.Instance);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*1 wager(s)*");
        (await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM [Wagers]").SingleAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Migration_WithOldWagers_RefusesToRun()
    {
        await using var db = NewGuardDatabase();
        await SeedOldSchemaAsync(db);

        var act = () => db.Database.MigrateAsync();

        (await act.Should().ThrowAsync<SqlException>()).Which.Number.Should().Be(50020);
        (await db.Database.GetAppliedMigrationsAsync()).Should().NotContain(AccountsServiceIds.Id);
    }

    [Fact]
    public async Task MigrationGuard_InDevelopment_DropsOldWagers_ThenMigrationRuns()
    {
        await using var db = NewGuardDatabase();
        await SeedOldSchemaAsync(db);

        await AccountsIdsMigrationGuard.PrepareAsync(db, Environment("Development"), NullLogger.Instance);
        await db.Database.MigrateAsync();

        (await db.Database.GetAppliedMigrationsAsync()).Should().Contain(AccountsServiceIds.Id);
        (await db.Wagers.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Migration_RollbackWithNewWagers_RefusesToRun()
    {
        await using var db = NewGuardDatabase();
        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync();
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO [Wagers] (CustomerId, AgentId, CustomerLoginName, WagerType, Status, RiskAmount, WinAmount, CreatedAt)
                VALUES (424242, 77, 'accounts-cust', 1, 1, 10, 9.09, SYSUTCDATETIME());
            """);

        var act = () => db.GetService<IMigrator>().MigrateAsync(InitialCreateId);

        (await act.Should().ThrowAsync<SqlException>()).Which.Number.Should().Be(50021);
        (await db.Database.GetAppliedMigrationsAsync()).Should().Contain(AccountsServiceIds.Id);
    }

    // ── Phase 3: betting's copies of customers and agents are gone ──────────────────

    [Fact]
    public async Task Migrations_DropTheAccountsCopies()
    {
        await using var db = NewGuardDatabase();
        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync();

        var tables = await db.Database.SqlQueryRaw<string>(
            "SELECT TABLE_NAME AS [Value] FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_TYPE = 'BASE TABLE'").ToListAsync();
        tables.Should().NotContain(["Agents", "AgentPermissions", "Customers", "CustomerBalances", "CustomerLimits", "Transactions"]);
        tables.Should().Contain(["Wagers", "WagerItems", "LineShades", "Games"]);
    }

    [Fact]
    public async Task DropAccountsCopies_WithOldTransactions_RefusesToRun()
    {
        await using var db = NewGuardDatabase();
        await db.Database.EnsureDeletedAsync();
        await db.GetService<IMigrator>().MigrateAsync(InitialCreateId);
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO [Agents] (LoginName, PasswordHash, Name, AgentType, CreatedAt) VALUES ('old-agent', 'x', 'Old', 2, SYSUTCDATETIME());
            INSERT INTO [Customers] (LoginName, PasswordHash, FirstName, LastName, AgentId, Status, IsVip, CreatedAt)
                VALUES ('old-cust', 'x', 'Old', 'Customer', SCOPE_IDENTITY(), 1, 0, SYSUTCDATETIME());
            INSERT INTO [Transactions] (CustomerId, TransactionType, Amount, BalanceBefore, BalanceAfter, CreatedBy, CreatedAt)
                SELECT Id, 1, 50, 0, 50, 'old', SYSUTCDATETIME() FROM [Customers] WHERE LoginName = 'old-cust';
            """);

        var act = () => db.Database.MigrateAsync();

        (await act.Should().ThrowAsync<SqlException>()).Which.Number.Should().Be(50022);
        (await db.Database.GetAppliedMigrationsAsync()).Should().NotContain(DropAccountsCopies.Id);
    }

    private sealed record IdResponse(int Id);
    private sealed record WagerView(int Id, int CustomerId, string CustomerLoginName);
}
