using BettingService.Data;
using BettingService.Entities;
using BettingService.Migrations;
using BettingService.Services;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BettingService.Tests.Integration;

/// <summary>
/// The finding #20 migrations against a real SQL Server, each on its own scratch database
/// (<c>BettingGuardTest</c>) of the shared container: phase 2 (<see cref="AccountsServiceIds"/>
/// and its startup guard) and phase 3 (<see cref="DropAccountsCopies"/>).
/// </summary>
[Collection("Betting Integration")]
public class BettingMigrationsIntegrationTests(BettingApiFactory factory)
{
    // ── Phase 2: accounts-service ids ─────────────────────────────────────────────

    private const string InitialCreateId = "20260409120000_InitialCreate";

    private BettingDbContext NewGuardDatabase() =>
        new(new DbContextOptionsBuilder<BettingDbContext>()
            .UseSqlServer(factory.GetConnectionString("BettingGuardTest")).Options);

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

    /// <summary>A database on InitialCreate holding one old money movement in <c>Transactions</c>.</summary>
    private static async Task SeedOldTransactionAsync(BettingDbContext db)
    {
        await db.Database.EnsureDeletedAsync();
        await db.GetService<IMigrator>().MigrateAsync(InitialCreateId);
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO [Agents] (LoginName, PasswordHash, Name, AgentType, CreatedAt) VALUES ('old-agent', 'x', 'Old', 2, SYSUTCDATETIME());
            INSERT INTO [Customers] (LoginName, PasswordHash, FirstName, LastName, AgentId, Status, IsVip, CreatedAt)
                VALUES ('old-cust', 'x', 'Old', 'Customer', SCOPE_IDENTITY(), 1, 0, SYSUTCDATETIME());
            INSERT INTO [Transactions] (CustomerId, TransactionType, Amount, BalanceBefore, BalanceAfter, CreatedBy, CreatedAt)
                SELECT Id, 1, 50, 0, 50, 'old', SYSUTCDATETIME() FROM [Customers] WHERE LoginName = 'old-cust';
            """);
    }

    [Fact]
    public async Task DropAccountsCopies_WithOldTransactions_RefusesToRun()
    {
        await using var db = NewGuardDatabase();
        await SeedOldTransactionAsync(db);

        var act = () => db.Database.MigrateAsync();

        (await act.Should().ThrowAsync<SqlException>()).Which.Number.Should().Be(50022);
        (await db.Database.GetAppliedMigrationsAsync()).Should().NotContain(DropAccountsCopies.Id);
    }

    // ── Points recorded with each leg (grading fix) ─────────────────────────────────

    [Fact]
    public async Task AddPointsAtTimeOfWager_FillsPendingLegsFromTheCurrentLine_Only()
    {
        await using var db = NewGuardDatabase();
        await db.Database.EnsureDeletedAsync();
        await db.GetService<IMigrator>().MigrateAsync(DropAccountsCopies.Id);
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO [SportTypes] (Name, Code, DisplayOrder) VALUES ('Football', 'FB', 1);
            INSERT INTO [Games] (SportTypeId, HomeTeam, AwayTeam, GameDate, Status, CreatedAt)
                VALUES (SCOPE_IDENTITY(), 'H', 'A', SYSUTCDATETIME(), 1, SYSUTCDATETIME());
            INSERT INTO [GamePeriods] (GameId, PeriodDescription, PeriodNumber) VALUES (SCOPE_IDENTITY(), 'Full Game', 0);
            DECLARE @period int = SCOPE_IDENTITY();
            INSERT INTO [LineSets] (GamePeriodId, Spread, SpreadJuice, Total, OverJuice, UnderJuice, LastModified)
                VALUES (@period, -3.5, -110, 47.5, -110, -110, SYSUTCDATETIME());
            INSERT INTO [Wagers] (CustomerId, AgentId, CustomerLoginName, WagerType, Status, RiskAmount, WinAmount, CreatedAt)
                VALUES (1, 1, 'c', 1, 1, 110, 100, SYSUTCDATETIME());
            DECLARE @wager int = SCOPE_IDENTITY();
            -- pending spread, pending total, pending moneyline, graded spread
            INSERT INTO [WagerItems] (WagerId, GamePeriodId, ItemType, Side, LineAtTimeOfWager, Status) VALUES
                (@wager, @period, 1, 1, -110, 1), (@wager, @period, 3, 3, -110, 1),
                (@wager, @period, 2, 1, -150, 1), (@wager, @period, 1, 2, -110, 2);
            """);

        await db.Database.MigrateAsync();

        var points = await db.Database.SqlQueryRaw<decimal?>(
            "SELECT PointsAtTimeOfWager AS [Value] FROM [WagerItems] ORDER BY Id").ToListAsync();
        points.Should().Equal(-3.5m, 47.5m, null, null);
        (await db.Database.GetAppliedMigrationsAsync()).Should().Contain(AddPointsAtTimeOfWager.Id);
    }

    [Fact]
    public async Task AddPointsAtTimeOfWager_Completes_WhenTheSqlScriptAddedTheColumnFirst()
    {
        await using var db = NewGuardDatabase();
        await db.Database.EnsureDeletedAsync();
        await db.GetService<IMigrator>().MigrateAsync(DropAccountsCopies.Id);
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE [WagerItems] ADD [PointsAtTimeOfWager] decimal(6,2) NULL;");

        await db.Database.MigrateAsync();

        (await db.Database.GetAppliedMigrationsAsync()).Should().Contain(AddPointsAtTimeOfWager.Id);
    }

    // ── Teaser and if-bet terms ─────────────────────────────────────────────────────

    [Fact]
    public async Task AddTeaserAndIfBetTerms_NumbersExistingLegsByIdWithinTheirWager()
    {
        await using var db = NewGuardDatabase();
        await db.Database.EnsureDeletedAsync();
        await db.GetService<IMigrator>().MigrateAsync(AddPointsAtTimeOfWager.Id);
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO [SportTypes] (Name, Code, DisplayOrder) VALUES ('Football', 'FB', 1);
            INSERT INTO [Games] (SportTypeId, HomeTeam, AwayTeam, GameDate, Status, CreatedAt)
                VALUES (SCOPE_IDENTITY(), 'H', 'A', SYSUTCDATETIME(), 1, SYSUTCDATETIME());
            INSERT INTO [GamePeriods] (GameId, PeriodDescription, PeriodNumber) VALUES (SCOPE_IDENTITY(), 'Full Game', 0);
            DECLARE @period int = SCOPE_IDENTITY();
            INSERT INTO [Wagers] (CustomerId, AgentId, CustomerLoginName, WagerType, Status, RiskAmount, WinAmount, CreatedAt)
                VALUES (1, 1, 'c', 2, 1, 10, 26, SYSUTCDATETIME()), (1, 1, 'c', 1, 1, 11, 10, SYSUTCDATETIME());
            DECLARE @first int = (SELECT MIN(Id) FROM [Wagers]), @second int = (SELECT MAX(Id) FROM [Wagers]);
            INSERT INTO [WagerItems] (WagerId, GamePeriodId, ItemType, Side, LineAtTimeOfWager, Status) VALUES
                (@first, @period, 2, 1, -110, 1), (@second, @period, 2, 1, -110, 1),
                (@first, @period, 2, 2, -110, 1);
            """);

        await db.Database.MigrateAsync();

        var legs = await db.Database.SqlQueryRaw<int>(
            "SELECT LegNumber AS [Value] FROM [WagerItems] ORDER BY Id").ToListAsync();
        legs.Should().Equal(1, 1, 2);
        (await db.Database.GetAppliedMigrationsAsync()).Should().Contain(AddTeaserAndIfBetTerms.Id);
    }

    [Fact]
    public async Task AddTeaserAndIfBetTerms_Completes_WhenTheSqlScriptAddedTheColumnsFirst()
    {
        await using var db = NewGuardDatabase();
        await db.Database.EnsureDeletedAsync();
        await db.GetService<IMigrator>().MigrateAsync(AddPointsAtTimeOfWager.Id);
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE [Wagers] ADD [ContinueOnPush] bit NOT NULL CONSTRAINT [DF_Wagers_ContinueOnPush] DEFAULT CAST(0 AS bit),
                                     [TeaserTerms] nvarchar(max) NULL;
            ALTER TABLE [WagerItems] ADD [LegNumber] int NOT NULL CONSTRAINT [DF_WagerItems_LegNumber] DEFAULT 0,
                                         [RiskAmount] decimal(18,2) NULL, [WinAmount] decimal(18,2) NULL;
            """);

        await db.Database.MigrateAsync();

        (await db.Database.GetAppliedMigrationsAsync()).Should().Contain(AddTeaserAndIfBetTerms.Id);
    }

    [Fact]
    public async Task TeaserTerms_RoundTripThroughTheJsonColumn_AndTheMigrationRollsBack()
    {
        await using var db = NewGuardDatabase();
        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync();
        db.Wagers.Add(new Wager
        {
            CustomerId = 1, AgentId = 1, CustomerLoginName = "c", WagerType = WagerType.Teaser, RiskAmount = 110m,
            WinAmount = 100m, ContinueOnPush = true,
            Teaser = new TeaserTerms
            {
                Ties = TeaserTieRule.Loss,
                PayCard = [new TeaserPayout { Legs = 2, Price = -110m }, new TeaserPayout { Legs = 3, Price = 160m }]
            }
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var stored = await db.Wagers.SingleAsync();
        stored.ContinueOnPush.Should().BeTrue();
        stored.Teaser!.Ties.Should().Be(TeaserTieRule.Loss);
        stored.Teaser.PayCard.Select(p => (p.Legs, p.Price)).Should().Equal((2, -110m), (3, 160m));

        await db.GetService<IMigrator>().MigrateAsync(AddPointsAtTimeOfWager.Id);
        (await db.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS [Value] FROM sys.columns WHERE object_id = OBJECT_ID('Wagers') AND name = 'TeaserTerms'").SingleAsync())
            .Should().Be(0);
    }

    // ── Teaser setup ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AddTeaserSpecs_Completes_WhenTheSqlScriptCreatedTheTablesFirst_AndRollsBack()
    {
        await using var db = NewGuardDatabase();
        await db.Database.EnsureDeletedAsync();
        await db.GetService<IMigrator>().MigrateAsync(AddTeaserAndIfBetTerms.Id);
        await db.Database.ExecuteSqlRawAsync(AddTeaserSpecs.CreateTablesSql);

        await db.Database.MigrateAsync();
        (await db.Database.GetAppliedMigrationsAsync()).Should().Contain(AddTeaserSpecs.Id);

        var sport = new SportType { Name = "Teased sport", Code = "TS" };
        db.SportTypes.Add(sport);
        await db.SaveChangesAsync();
        db.TeaserSpecs.Add(new TeaserSpec
        {
            Name = "6pt", MinPicks = 2, MaxPicks = 2,
            SportRules = [new TeaserSportRule { SportTypeId = sport.Id, ItemType = WagerItemType.Spread, Points = 6m }],
            PayCard = [new TeaserPayCardEntry { LegsPicked = 2, LegsWon = 2, Price = -110m }]
        });
        await db.SaveChangesAsync();

        await db.GetService<IMigrator>().MigrateAsync(AddTeaserAndIfBetTerms.Id);
        (await db.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS [Value] FROM sys.tables WHERE name IN ('TeaserSpecs', 'TeaserSportRules', 'TeaserPayCards')").SingleAsync())
            .Should().Be(0);
    }

    [Fact]
    public async Task AddCustomerTeasers_Completes_WhenTheSqlScriptRanFirst_KeepsTeasersInTheBaseOffering_AndRollsBack()
    {
        await using var db = NewGuardDatabase();
        await db.Database.EnsureDeletedAsync();
        await db.GetService<IMigrator>().MigrateAsync(AddTeaserSpecs.Id);
        var sport = new SportType { Name = "Listed sport", Code = "LS" };
        db.SportTypes.Add(sport);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO TeaserSpecs (Name, Ties, MinPicks, MaxPicks, IsSuspended, CreatedAt) VALUES ('Existing', 0, 2, 2, 0, SYSUTCDATETIME())");
        await db.Database.ExecuteSqlRawAsync(AddCustomerTeasers.CreateTablesSql);

        await db.Database.MigrateAsync();
        (await db.Database.GetAppliedMigrationsAsync()).Should().Contain(AddCustomerTeasers.Id);
        db.ChangeTracker.Clear();
        (await db.TeaserSpecs.SingleAsync(t => t.Name == "Existing")).IsBaseOffering.Should().BeTrue("existing teasers stay offered to everyone");

        // An explicit false is stored despite the column default of 1, and a list round-trips.
        var special = new TeaserSpec { Name = "Special", MinPicks = 2, MaxPicks = 2, IsBaseOffering = false };
        db.TeaserSpecs.Add(special);
        await db.SaveChangesAsync();
        db.CustomerTeaserLists.Add(new CustomerTeaserList
        {
            CustomerId = 7, UpdatedBy = "agent", Teasers = [new CustomerTeaser { CustomerId = 7, TeaserSpecId = special.Id }]
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        (await db.TeaserSpecs.SingleAsync(t => t.Name == "Special")).IsBaseOffering.Should().BeFalse();
        (await db.OfferedTo(7).Select(t => t.Name).ToListAsync()).Should().Equal("Special");
        (await db.OfferedTo(8).Select(t => t.Name).ToListAsync()).Should().Equal("Existing");

        await db.GetService<IMigrator>().MigrateAsync(AddTeaserSpecs.Id);
        (await db.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS [Value] FROM sys.tables WHERE name IN ('CustomerTeaserLists', 'CustomerTeasers')").SingleAsync())
            .Should().Be(0);
        (await db.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS [Value] FROM sys.columns WHERE object_id = OBJECT_ID('TeaserSpecs') AND name = 'IsBaseOffering'").SingleAsync())
            .Should().Be(0);
    }

    [Fact]
    public async Task AddWagerPlacedBy_CompletesAfterTheScript_AndRollsBackOnlyWhileNoWagerRecordsWhoPlacedIt()
    {
        await using var db = NewGuardDatabase();
        await db.Database.EnsureDeletedAsync();
        await db.GetService<IMigrator>().MigrateAsync(AllowUnpricedTeaserLegs.Id);
        await db.Database.ExecuteSqlRawAsync(AddWagerPlacedBy.AddColumnSql);

        await db.Database.MigrateAsync();
        (await db.Database.GetAppliedMigrationsAsync()).Should().Contain(AddWagerPlacedBy.Id);

        db.Wagers.Add(new Wager
        {
            CustomerId = 1, AgentId = 1, CustomerLoginName = "c", WagerType = WagerType.Straight,
            RiskAmount = 110m, WinAmount = 100m, PlacedBy = "betmaker1"
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        (await db.Wagers.SingleAsync()).PlacedBy.Should().Be("betmaker1");

        var refused = async () => await db.GetService<IMigrator>().MigrateAsync(AllowUnpricedTeaserLegs.Id);
        (await refused.Should().ThrowAsync<SqlException>()).Which.Number.Should().Be(AddWagerPlacedBy.PlacedByRecordedError);
        (await db.Database.GetAppliedMigrationsAsync()).Should().Contain(AddWagerPlacedBy.Id, "the refused rollback changed nothing");

        await db.Database.ExecuteSqlRawAsync("UPDATE Wagers SET PlacedBy = NULL");
        await db.GetService<IMigrator>().MigrateAsync(AllowUnpricedTeaserLegs.Id);
        (await db.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS [Value] FROM sys.columns WHERE object_id = OBJECT_ID('Wagers') AND name = 'PlacedBy'").SingleAsync())
            .Should().Be(0);
    }

    [Fact]
    public async Task AllowUnpricedTeaserLegs_CompletesAfterTheScript_StoresAnUnpricedLeg_AndRollsBackOnlyWithoutOne()
    {
        await using var db = NewGuardDatabase();
        await db.Database.EnsureDeletedAsync();
        await db.GetService<IMigrator>().MigrateAsync(AddCustomerTeasers.Id);
        await db.Database.ExecuteSqlRawAsync(AllowUnpricedTeaserLegs.AllowNullSql);

        await db.Database.MigrateAsync();
        (await db.Database.GetAppliedMigrationsAsync()).Should().Contain(AllowUnpricedTeaserLegs.Id);

        var sport = new SportType { Name = "Unpriced sport", Code = "UP" };
        var period = new GamePeriod
        {
            Game = new Game { SportType = sport, HomeTeam = "H", AwayTeam = "A", GameDate = DateTime.UtcNow },
            PeriodDescription = "Full Game"
        };
        db.Wagers.Add(new Wager
        {
            CustomerId = 1, AgentId = 1, CustomerLoginName = "c", WagerType = WagerType.Teaser, RiskAmount = 110m, WinAmount = 100m,
            Items = [new WagerItem { GamePeriod = period, ItemType = WagerItemType.Spread, Side = WagerSide.Home, PointsAtTimeOfWager = 3m }]
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        (await db.WagerItems.SingleAsync()).LineAtTimeOfWager.Should().BeNull();

        var refused = async () => await db.GetService<IMigrator>().MigrateAsync(AddCustomerTeasers.Id);
        (await refused.Should().ThrowAsync<SqlException>()).Which.Number.Should().Be(AllowUnpricedTeaserLegs.UnpricedLegsError);
        (await db.Database.GetAppliedMigrationsAsync()).Should().Contain(AllowUnpricedTeaserLegs.Id, "the refused rollback changed nothing");

        await db.Database.ExecuteSqlRawAsync("UPDATE WagerItems SET LineAtTimeOfWager = -110");
        await db.GetService<IMigrator>().MigrateAsync(AddCustomerTeasers.Id);
        (await db.Database.SqlQueryRaw<bool>(
            "SELECT is_nullable AS [Value] FROM sys.columns WHERE object_id = OBJECT_ID('WagerItems') AND name = 'LineAtTimeOfWager'").SingleAsync())
            .Should().BeFalse();
    }

    // ── Column defaults vs. explicit values ───────────────────────────────────────

    [Fact]
    public async Task ExplicitFalse_IsStored_DespiteColumnDefaultOfTrue()
    {
        await using var db = NewGuardDatabase();
        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync();

        var sport = new SportType { Name = "Darts", Code = "DART", IsActive = false, DisplayOrder = 99 };
        var game = new Game { SportType = sport, HomeTeam = "H", AwayTeam = "A", GameDate = DateTime.UtcNow };
        var period = new GamePeriod { Game = game, PeriodDescription = "Full Game" };
        db.LineSets.Add(new LineSet
        {
            GamePeriod = period, OfferingSpread = false, OfferingMoneyLine = true, OfferingTotal = false
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        (await db.SportTypes.SingleAsync(s => s.Code == "DART")).IsActive.Should().BeFalse();
        var lines = await db.LineSets.SingleAsync();
        lines.OfferingSpread.Should().BeFalse();
        lines.OfferingMoneyLine.Should().BeTrue();
        lines.OfferingTotal.Should().BeFalse();
    }

    // ── Development startup: a migration refusing to run stops it ─────────────────

    [Fact]
    public async Task StartupMigrator_MigrationGuardRefusal_AbortsStartup()
    {
        await using var db = NewGuardDatabase();
        await SeedOldTransactionAsync(db);

        var act = () => StartupMigrator.MigrateAsync(db, Environment("Development"), NullLogger.Instance);

        (await act.Should().ThrowAsync<SqlException>()).Which.Number.Should().Be(50022);
    }
}
