using AccountsService.Data;
using AccountsService.Entities;
using AccountsService.Models.Requests;
using AccountsService.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AccountsService.Tests.Unit;

/// <summary>
/// Customer 1 ("player01"): credit limit 1,000, figure 0 → 1,000 available.
/// Customer 2 ("suspended"): inactive.
/// </summary>
public class LedgerServiceTests : IDisposable
{
    private const string Caller = "betting-service";
    private readonly string _dbName = Guid.NewGuid().ToString();
    private readonly AccountsDbContext _db;
    private readonly LedgerService _sut;

    public LedgerServiceTests()
    {
        _db  = NewContext();
        _sut = new LedgerService(_db, NullLogger<LedgerService>.Instance);

        _db.Agents.Add(new Agent { Id = 1, LoginName = "agent01", AgentType = AgentType.Agent, CreatedBy = "seed" });
        _db.Customers.AddRange(
            NewCustomer(1, "player01", isActive: true),
            NewCustomer(2, "suspended", isActive: false));
        _db.SaveChanges();
    }

    private AccountsDbContext NewContext() => new(new DbContextOptionsBuilder<AccountsDbContext>()
        .UseInMemoryDatabase(_dbName)
        .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
        .Options);

    private static Customer NewCustomer(int id, string login, bool isActive) => new()
    {
        Id = id, LoginName = login, AgentId = 1, IsActive = isActive, CreatedBy = "seed",
        Status  = isActive ? CustomerStatus.Active : CustomerStatus.Suspended,
        Balance = new CustomerBalance { CustomerId = id, CreditLimit = 1000m },
        Limits  = new CustomerLimits  { CustomerId = id }
    };

    private CustomerBalance ReadBalance(int customerId)
    {
        using var fresh = NewContext();
        return fresh.CustomerBalances.AsNoTracking().Single(b => b.CustomerId == customerId);
    }

    private static CreateHoldRequest Hold(string reference, decimal amount, int customerId = 1) =>
        new() { Reference = reference, CustomerId = customerId, Amount = amount };

    // ── Holds ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task CreateHold_ReservesFunds_WithoutChangingFigure()
    {
        var result = await _sut.CreateHoldAsync(Hold("w-1", 300m), Caller, default);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be("Held");
        result.Value.AvailableCredit.Should().Be(700m);
        var balance = ReadBalance(1);
        balance.PendingWagerBalance.Should().Be(300m);
        balance.PendingWagerCount.Should().Be(1);
        balance.CurrentBalance.Should().Be(0m);
    }

    [Fact]
    public async Task CreateHold_ByLoginName_ResolvesCustomer()
    {
        var request = new CreateHoldRequest { Reference = "w-login", CustomerLoginName = "player01", Amount = 10m };

        var result = await _sut.CreateHoldAsync(request, Caller, default);

        result.IsSuccess.Should().BeTrue();
        result.Value!.CustomerId.Should().Be(1);
    }

    [Fact]
    public async Task CreateHold_BeyondAvailableCredit_IsRejected()
    {
        await _sut.CreateHoldAsync(Hold("w-1", 900m), Caller, default);

        var result = await _sut.CreateHoldAsync(Hold("w-2", 200m), Caller, default);

        result.ErrorCode.Should().Be("INSUFFICIENT_CREDIT");
        ReadBalance(1).PendingWagerBalance.Should().Be(900m);
    }

    [Fact]
    public async Task CreateHold_ForInactiveCustomer_IsRejected()
    {
        var result = await _sut.CreateHoldAsync(Hold("w-x", 10m, customerId: 2), Caller, default);

        result.ErrorCode.Should().Be("CUSTOMER_INACTIVE");
    }

    [Fact]
    public async Task CreateHold_SameReferenceTwice_HoldsOnce()
    {
        await _sut.CreateHoldAsync(Hold("w-1", 300m), Caller, default);

        var replay = await _sut.CreateHoldAsync(Hold("w-1", 300m), Caller, default);

        replay.IsSuccess.Should().BeTrue();
        replay.Value!.IsReplay.Should().BeTrue();
        ReadBalance(1).PendingWagerBalance.Should().Be(300m);
    }

    [Fact]
    public async Task CreateHold_ReusedReferenceWithDifferentAmount_IsConflict()
    {
        await _sut.CreateHoldAsync(Hold("w-1", 300m), Caller, default);

        var result = await _sut.CreateHoldAsync(Hold("w-1", 400m), Caller, default);

        result.ErrorCode.Should().Be("REFERENCE_CONFLICT");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(1_000_000.01)]
    [InlineData(1.005)]
    public async Task CreateHold_InvalidAmount_IsRejected(decimal amount)
    {
        var result = await _sut.CreateHoldAsync(Hold("w-bad", amount), Caller, default);

        result.ErrorCode.Should().Be("INVALID_REQUEST");
    }

    [Fact]
    public async Task CreateHold_BothOrNeitherCustomerIdentifier_IsRejected()
    {
        var both    = new CreateHoldRequest { Reference = "a", CustomerId = 1, CustomerLoginName = "player01", Amount = 1m };
        var neither = new CreateHoldRequest { Reference = "b", Amount = 1m };

        (await _sut.CreateHoldAsync(both, Caller, default)).ErrorCode.Should().Be("INVALID_REQUEST");
        (await _sut.CreateHoldAsync(neither, Caller, default)).ErrorCode.Should().Be("INVALID_REQUEST");
    }

    // ── Settlement ──────────────────────────────────────────────────────────

    [Fact]
    public async Task SettleHold_Win_ReleasesHoldAndCreditsWinnings()
    {
        await _sut.CreateHoldAsync(Hold("w-1", 110m), Caller, default);

        var result = await _sut.SettleHoldAsync("w-1", new SettleHoldRequest { NetAmount = 100m }, Caller, default);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be("Settled");
        result.Value.TransactionId.Should().NotBeNull();
        var balance = ReadBalance(1);
        balance.PendingWagerBalance.Should().Be(0m);
        balance.PendingWagerCount.Should().Be(0);
        balance.CurrentBalance.Should().Be(100m);
        balance.AvailableCredit.Should().Be(1100m);
    }

    [Fact]
    public async Task SettleHold_Loss_DebitsTheRisk()
    {
        await _sut.CreateHoldAsync(Hold("w-1", 110m), Caller, default);

        await _sut.SettleHoldAsync("w-1", new SettleHoldRequest { NetAmount = -110m }, Caller, default);

        var balance = ReadBalance(1);
        balance.CurrentBalance.Should().Be(-110m);
        balance.AvailableCredit.Should().Be(890m);
        using var fresh = NewContext();
        fresh.CustomerTransactions.Single().Code.Should().Be(TransactionCode.Debit);
    }

    [Fact]
    public async Task SettleHold_Push_CreatesNoTransaction()
    {
        await _sut.CreateHoldAsync(Hold("w-1", 50m), Caller, default);

        var result = await _sut.SettleHoldAsync("w-1", new SettleHoldRequest { NetAmount = 0m }, Caller, default);

        result.Value!.TransactionId.Should().BeNull();
        ReadBalance(1).AvailableCredit.Should().Be(1000m);
    }

    [Fact]
    public async Task SettleHold_LossGreaterThanRisk_IsRejected()
    {
        await _sut.CreateHoldAsync(Hold("w-1", 50m), Caller, default);

        var result = await _sut.SettleHoldAsync("w-1", new SettleHoldRequest { NetAmount = -51m }, Caller, default);

        result.ErrorCode.Should().Be("INVALID_REQUEST");
        ReadBalance(1).PendingWagerBalance.Should().Be(50m);
    }

    [Fact]
    public async Task SettleHold_Twice_SameResultIsReplay_DifferentResultIsRejected()
    {
        await _sut.CreateHoldAsync(Hold("w-1", 50m), Caller, default);
        await _sut.SettleHoldAsync("w-1", new SettleHoldRequest { NetAmount = 45m }, Caller, default);

        var replay   = await _sut.SettleHoldAsync("w-1", new SettleHoldRequest { NetAmount = 45m }, Caller, default);
        var conflict = await _sut.SettleHoldAsync("w-1", new SettleHoldRequest { NetAmount = -50m }, Caller, default);

        replay.Value!.IsReplay.Should().BeTrue();
        conflict.ErrorCode.Should().Be("INVALID_STATE");
        ReadBalance(1).CurrentBalance.Should().Be(45m, "money must move exactly once");
    }

    [Fact]
    public async Task ReleaseHold_ReturnsFunds_AndCannotBeSettledAfterwards()
    {
        await _sut.CreateHoldAsync(Hold("w-1", 50m), Caller, default);

        var released = await _sut.ReleaseHoldAsync("w-1", Caller, default);
        var settle   = await _sut.SettleHoldAsync("w-1", new SettleHoldRequest { NetAmount = 10m }, Caller, default);

        released.Value!.Status.Should().Be("Released");
        settle.ErrorCode.Should().Be("INVALID_STATE");
        ReadBalance(1).AvailableCredit.Should().Be(1000m);
    }

    [Fact]
    public async Task SettleHold_UnknownReference_IsNotFound()
    {
        var result = await _sut.SettleHoldAsync("nope", new SettleHoldRequest { NetAmount = 1m }, Caller, default);

        result.ErrorCode.Should().Be("NOT_FOUND");
    }

    // ── Debits / credits ────────────────────────────────────────────────────

    [Fact]
    public async Task PostDebit_LowersFigure_AndIsIdempotent()
    {
        var request = new PostLedgerEntryRequest { Reference = "lottery:1", CustomerId = 1, Amount = 20m };

        var first  = await _sut.PostDebitAsync(request, "lottery-service", default);
        var second = await _sut.PostDebitAsync(request, "lottery-service", default);

        first.Value!.Status.Should().Be("Posted");
        second.Value!.IsReplay.Should().BeTrue();
        ReadBalance(1).CurrentBalance.Should().Be(-20m);
    }

    [Fact]
    public async Task PostDebit_BeyondAvailableCredit_IsRejected()
    {
        var request = new PostLedgerEntryRequest { Reference = "casino:1", CustomerId = 1, Amount = 1000.01m };

        var result = await _sut.PostDebitAsync(request, "casino-service", default);

        result.ErrorCode.Should().Be("INSUFFICIENT_CREDIT");
    }

    [Fact]
    public async Task PostCredit_RaisesFigure_EvenForInactiveCustomer()
    {
        var request = new PostLedgerEntryRequest { Reference = "casino:sale:1", CustomerId = 2, Amount = 75m };

        var result = await _sut.PostCreditAsync(request, "casino-service", default);

        result.IsSuccess.Should().BeTrue();
        ReadBalance(2).CurrentBalance.Should().Be(75m);
    }

    [Fact]
    public async Task GetByReference_ReturnsOperation()
    {
        await _sut.CreateHoldAsync(Hold("w-1", 5m), Caller, default);

        var result = await _sut.GetByReferenceAsync("w-1", default);

        result.Value!.Kind.Should().Be("Hold");
    }

    public void Dispose() => _db.Dispose();
}
