using AccountsService.Data;
using AccountsService.Entities;
using AccountsService.Models.Requests;
using AccountsService.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace AccountsService.Tests.Integration;

/// <summary>
/// Races only SQL Server's unique indexes can settle: another request inserts the same login,
/// ledger reference or settlement week between this request's check and its insert. An
/// interceptor makes the competing insert, from a second context, at exactly that moment.
/// </summary>
[Collection("Accounts Integration")]
public class ConcurrencyRaceIntegrationTests(AccountsApiFactory factory) : IAsyncLifetime
{
    public Task InitializeAsync() => factory.ResetDatabaseAsync();
    public Task DisposeAsync()    => Task.CompletedTask;

    /// <summary>Just before the first save that adds a <typeparamref name="T"/>, commits the competitor's row.</summary>
    private sealed class CompetingInsert<T>(Func<AccountsDbContext, Task> competitor, Func<AccountsDbContext> newContext)
        : SaveChangesInterceptor where T : class
    {
        public bool Fired { get; private set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!Fired && eventData.Context!.ChangeTracker.Entries<T>().Any(e => e.State == EntityState.Added))
            {
                Fired = true;
                await using var other = newContext();
                await competitor(other);
                await other.SaveChangesAsync(cancellationToken);
            }
            return await base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    // Same provider settings as the service (retrying execution strategy), but contexts this test owns.
    private DbContextOptionsBuilder<AccountsDbContext> SqlOptions() => new DbContextOptionsBuilder<AccountsDbContext>()
        .UseSqlServer(factory.ConnectionString, sql => sql.EnableRetryOnFailure(maxRetryCount: 5));

    private AccountsDbContext NewContext() => new(SqlOptions().Options);

    private AccountsDbContext RacingContext<T>(Func<AccountsDbContext, Task> competitor, out CompetingInsert<T> race)
        where T : class
    {
        race = new CompetingInsert<T>(competitor, NewContext);
        return new AccountsDbContext(SqlOptions().AddInterceptors(race).Options);
    }

    // ─── Ledger reference ────────────────────────────────────────────────────

    private static Func<AccountsDbContext, Task> CompetingLedgerDebit(string reference, int customerId, decimal amount) => db =>
    {
        db.LedgerOperations.Add(new LedgerOperation
        {
            Reference = reference, CustomerId = customerId, Kind = LedgerOperationKind.Debit,
            Status = LedgerOperationStatus.Posted, Amount = amount, Source = "betting-service", CreatedBy = "betting-service",
        });
        return Task.CompletedTask;
    };

    [Fact]
    public async Task LedgerDebit_WhenTheSameRequestWinsTheRace_AnswersAsAReplayAndMovesNoMoney()
    {
        var customerId = await factory.SeedCustomerAsync();
        await using var db = RacingContext<LedgerOperation>(CompetingLedgerDebit("race-1", customerId, 10m), out var race);
        var sut = new LedgerService(db, NullLogger<LedgerService>.Instance);

        var result = await sut.PostDebitAsync(
            new PostLedgerEntryRequest { Reference = "race-1", CustomerId = customerId, Amount = 10m }, "betting-service",
            CancellationToken.None);

        race.Fired.Should().BeTrue();
        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.IsReplay.Should().BeTrue();
        await using var check = NewContext();
        (await check.CustomerBalances.SingleAsync(b => b.CustomerId == customerId)).CurrentBalance
            .Should().Be(0m, "the losing request's debit was rolled back with its insert");
        (await check.CustomerTransactions.CountAsync(t => t.CustomerId == customerId)).Should().Be(0);
        (await check.LedgerOperations.CountAsync(o => o.Reference == "race-1")).Should().Be(1);
    }

    [Fact]
    public async Task LedgerDebit_WhenADifferentRequestWinsTheRace_IsAReferenceConflict()
    {
        var customerId = await factory.SeedCustomerAsync();
        await using var db = RacingContext<LedgerOperation>(CompetingLedgerDebit("race-2", customerId, 99m), out _);
        var sut = new LedgerService(db, NullLogger<LedgerService>.Instance);

        var result = await sut.PostDebitAsync(
            new PostLedgerEntryRequest { Reference = "race-2", CustomerId = customerId, Amount = 10m }, "betting-service",
            CancellationToken.None);

        result.ErrorCode.Should().Be("REFERENCE_CONFLICT");
    }

    // ─── Login names ─────────────────────────────────────────────────────────

    [Fact]
    public async Task CreateCustomer_WhenTheLoginIsTakenMidRequest_IsADuplicateLogin()
    {
        var agentId = await factory.SeedAgentAsync();
        await using var db = RacingContext<Customer>(other =>
        {
            other.Customers.Add(new Customer { LoginName = "racer", AgentId = agentId, CreatedBy = "other" });
            return Task.CompletedTask;
        }, out var race);
        var sut = new CustomerService(db, NullLogger<CustomerService>.Instance);

        var result = await sut.CreateCustomerAsync(new CreateCustomerRequest
        {
            LoginName = "racer", AgentId = agentId, CreditLimit = 100m, CreatedBy = "test",
        }, CancellationToken.None);

        race.Fired.Should().BeTrue();
        result.ErrorCode.Should().Be("DUPLICATE_LOGIN");
    }

    [Fact]
    public async Task CreateAgent_WhenTheLoginIsTakenMidRequest_IsADuplicateLoginWithNoAuthLogin()
    {
        await using var db = RacingContext<Agent>(other =>
        {
            other.Agents.Add(new Agent { LoginName = "raceagent", CreatedBy = "other" });
            return Task.CompletedTask;
        }, out var race);
        var provisioning = Substitute.For<IAuthProvisioningService>();
        var sut = new AgentService(db, provisioning, NullLogger<AgentService>.Instance);

        var result = await sut.CreateAgentAsync(new CreateAgentRequest
        {
            LoginName = "raceagent", AgentType = AgentType.Master, CreditLimitMax = 1m, CreatedBy = "test",
        }, CancellationToken.None);

        race.Fired.Should().BeTrue();
        result.ErrorCode.Should().Be("DUPLICATE_LOGIN");
        provisioning.ReceivedCalls().Should().BeEmpty();
    }

    // ─── Settlement week ─────────────────────────────────────────────────────

    private static readonly DateTime WeekEnding = new(2026, 11, 28);

    private static Func<AccountsDbContext, Task> CompetingDistribution(int agentId, bool confirmed) => db =>
    {
        db.AgentDistributions.Add(new AgentDistribution
        {
            AgentId = agentId, WeekEnding = WeekEnding, NetAmount = -1m, IsConfirmed = confirmed, CalculatedBy = "other",
        });
        return Task.CompletedTask;
    };

    [Fact]
    public async Task CalculateDistribution_WhenAnotherCalculationInsertsTheWeekFirst_RecalculatesThatRow()
    {
        var agentId = await factory.SeedAgentAsync();
        await using var db = RacingContext<AgentDistribution>(CompetingDistribution(agentId, confirmed: false), out var race);
        var sut = new AgentService(db, Substitute.For<IAuthProvisioningService>(), NullLogger<AgentService>.Instance);

        var result = await sut.CalculateDistributionAsync(agentId, WeekEnding, "tester", CancellationToken.None);

        race.Fired.Should().BeTrue();
        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.NetAmount.Should().Be(0m);
        await using var check = NewContext();
        var rows = await check.AgentDistributions.Where(d => d.AgentId == agentId).ToListAsync();
        rows.Should().ContainSingle().Which.CalculatedBy.Should().Be("tester");
    }

    [Fact]
    public async Task CalculateDistribution_WhenTheWinnerAlreadyConfirmedTheWeek_IsRefused()
    {
        var agentId = await factory.SeedAgentAsync();
        await using var db = RacingContext<AgentDistribution>(CompetingDistribution(agentId, confirmed: true), out _);
        var sut = new AgentService(db, Substitute.For<IAuthProvisioningService>(), NullLogger<AgentService>.Instance);

        var result = await sut.CalculateDistributionAsync(agentId, WeekEnding, "tester", CancellationToken.None);

        result.ErrorCode.Should().Be("ALREADY_CONFIRMED");
    }
}
