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

/// <summary>Throws the configured exception on the next N saves.</summary>
internal sealed class FailingSaves : SaveChangesInterceptor
{
    public int Remaining { get; set; }
    public Func<Exception> Error { get; set; } = () => new DbUpdateConcurrencyException("lost the race");
    public int Thrown { get; private set; }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (Remaining > 0)
        {
            Remaining--;
            Thrown++;
            throw Error();
        }
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }
}

/// <summary>Shared in-memory accounts: agent 1 with an active customer 1 (limit 1,000) and a suspended customer 2.</summary>
public abstract class MoneyPathTestBase : IDisposable
{
    private protected readonly FailingSaves Failures = new();
    private readonly string _dbName = Guid.NewGuid().ToString();
    private protected readonly AccountsDbContext Db;

    protected MoneyPathTestBase()
    {
        Db = NewContext(withFailures: true);
        Db.Agents.Add(new Agent { Id = 1, LoginName = "agent01", CreditLimitMax = 10_000m, CreatedBy = "seed" });
        Db.Customers.AddRange(Customer(1, "player01", active: true), Customer(2, "suspended", active: false));
        Db.SaveChanges();
        Db.ChangeTracker.Clear();
    }

    private static Customer Customer(int id, string login, bool active) => new()
    {
        Id = id, LoginName = login, AgentId = 1, IsActive = active, CreatedBy = "seed",
        Status  = active ? CustomerStatus.Active : CustomerStatus.Suspended,
        Balance = new CustomerBalance { CustomerId = id, CreditLimit = 1_000m },
        Limits  = new CustomerLimits { CustomerId = id },
    };

    private protected AccountsDbContext NewContext(bool withFailures = false)
    {
        var builder = new DbContextOptionsBuilder<AccountsDbContext>()
            .UseInMemoryDatabase(_dbName)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
        if (withFailures) builder.AddInterceptors(Failures);
        return new AccountsDbContext(builder.Options);
    }

    private protected CustomerBalance Balance(int customerId)
    {
        using var fresh = NewContext();
        return fresh.CustomerBalances.Single(b => b.CustomerId == customerId);
    }

    public void Dispose() => Db.Dispose();
}

public class TransactionServiceEdgeCaseTests : MoneyPathTestBase
{
    private readonly TransactionService _sut;

    public TransactionServiceEdgeCaseTests() => _sut = new TransactionService(Db, NullLogger<TransactionService>.Instance);

    private static CreateTransactionRequest Line(
        int customerId, TransactionCode code, decimal amount, TransactionType type = TransactionType.Cash) => new()
    {
        CustomerId = customerId, Code = code, Type = type, Amount = amount, EnteredBy = "cashier",
    };

    [Theory]
    [InlineData(0, 10, "CustomerId must be positive.")]
    [InlineData(-1, 10, "CustomerId must be positive.")]
    [InlineData(1, 0, "Amount must be greater than 0")]
    [InlineData(1, 10.001, "Amount cannot have more than 2 decimal places.")]
    public async Task Create_WithAnInvalidRequest_IsRefusedBeforeTouchingTheDatabase(int customerId, decimal amount, string message)
    {
        var result = await _sut.CreateTransactionAsync(Line(customerId, TransactionCode.Credit, amount), CancellationToken.None);

        result.ErrorCode.Should().Be("INVALID_REQUEST");
        result.Error.Should().StartWith(message);
    }

    [Fact]
    public async Task Create_ADebitOfExactlyTheAvailableCredit_IsAllowed()
    {
        var result = await _sut.CreateTransactionAsync(Line(1, TransactionCode.Debit, 1_000m), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        Balance(1).CurrentBalance.Should().Be(-1_000m);
    }

    [Fact]
    public async Task Create_WhenAnotherWriterWinsTheRace_RetriesFromTheFreshBalance()
    {
        Failures.Remaining = 2;

        var result = await _sut.CreateTransactionAsync(Line(1, TransactionCode.Credit, 50m), CancellationToken.None);

        result.Value!.BalanceBefore.Should().Be(0m);
        result.Value.BalanceAfter.Should().Be(50m);
        Failures.Thrown.Should().Be(2);
        Balance(1).CurrentBalance.Should().Be(50m);
    }

    [Fact]
    public async Task Create_WhenEveryAttemptLosesTheRace_GivesUpAfterTheRetryLimit()
    {
        Failures.Remaining = BalanceWriteExecutor.MaxConcurrencyRetries;

        var act = () => _sut.CreateTransactionAsync(Line(1, TransactionCode.Credit, 50m), CancellationToken.None);

        await act.Should().ThrowAsync<DbUpdateConcurrencyException>();
        Failures.Thrown.Should().Be(BalanceWriteExecutor.MaxConcurrencyRetries);
        Balance(1).CurrentBalance.Should().Be(0m);
    }

    [Fact]
    public async Task Create_WhenTheSaveFailsForAnotherReason_IsNotRetried()
    {
        Failures.Remaining = 5;
        Failures.Error = () => new DbUpdateException("disk full");

        var act = () => _sut.CreateTransactionAsync(Line(1, TransactionCode.Credit, 50m), CancellationToken.None);

        await act.Should().ThrowAsync<DbUpdateException>().WithMessage("disk full");
        Failures.Thrown.Should().Be(1);
    }

    [Fact]
    public async Task Batch_ContinuesPastFailuresByDefaultAndReportsEachLine()
    {
        var result = await _sut.CreateBatchAsync(new BatchCreateTransactionRequest
        {
            Transactions =
            [
                Line(1, TransactionCode.Credit, 100m),
                Line(2, TransactionCode.Credit, 5m),       // suspended
                Line(999, TransactionCode.Credit, 5m),     // unknown
                Line(1, TransactionCode.Debit, 30m),
            ],
        }, CancellationToken.None);

        result.TotalRequested.Should().Be(4);
        result.Succeeded.Should().Be(2);
        result.Failed.Should().Be(2);
        result.Results.Select(r => (r.Index, r.IsSuccess, r.ErrorCode)).Should().Equal(
            (0, true, null), (1, false, "CUSTOMER_INACTIVE"), (2, false, "NOT_FOUND"), (3, true, null));
        result.Results[3].Transaction!.BalanceAfter.Should().Be(70m);
        Balance(1).CurrentBalance.Should().Be(70m);
    }

    [Fact]
    public async Task Batch_WithStopOnFirstError_StopsAtTheFailingLine()
    {
        var result = await _sut.CreateBatchAsync(new BatchCreateTransactionRequest
        {
            StopOnFirstError = true,
            Transactions =
            [
                Line(1, TransactionCode.Credit, 100m),
                Line(1, TransactionCode.Debit, 5_000m),   // beyond available credit
                Line(1, TransactionCode.Credit, 1m),
            ],
        }, CancellationToken.None);

        result.Results.Should().HaveCount(2);
        result.Results[1].ErrorCode.Should().Be("INSUFFICIENT_CREDIT");
        result.Succeeded.Should().Be(1);
        result.Failed.Should().Be(1);
        Balance(1).CurrentBalance.Should().Be(100m, "the line after the failure never ran");
    }

    [Fact]
    public async Task GetTransactionById_FindsItOrAnswersNotFound()
    {
        var created = await _sut.CreateTransactionAsync(Line(1, TransactionCode.Credit, 10m), CancellationToken.None);

        (await _sut.GetTransactionByIdAsync(created.Value!.Id, CancellationToken.None)).Value!.Amount.Should().Be(10m);
        (await _sut.GetTransactionByIdAsync(999, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
    }

    [Fact]
    public async Task Verify_UnknownTransaction_ReturnsNotFound() =>
        (await _sut.VerifyTransactionAsync(999, "boss", CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");

    [Fact]
    public async Task GetTransactions_NormalizesPagingAndListsNewestFirst()
    {
        await _sut.CreateTransactionAsync(Line(1, TransactionCode.Credit, 1m), CancellationToken.None);
        await Task.Delay(5);
        await _sut.CreateTransactionAsync(Line(1, TransactionCode.Credit, 2m), CancellationToken.None);

        var result = await _sut.GetTransactionsAsync(1, TransactionListFilter.All, page: -3, pageSize: 1_000, CancellationToken.None);

        result.Value!.Page.Should().Be(1);
        result.Value.PageSize.Should().Be(200);
        result.Value.Items.Select(t => t.Amount).Should().Equal(2m, 1m);
    }
}

public class LedgerServiceEdgeCaseTests : MoneyPathTestBase
{
    private const string Caller = "betting-service";
    private readonly LedgerService _sut;

    public LedgerServiceEdgeCaseTests() => _sut = new LedgerService(Db, NullLogger<LedgerService>.Instance);

    private Task<Common.Result<Models.Responses.LedgerOperationResponse>> Hold(string reference, decimal amount = 100m) =>
        _sut.CreateHoldAsync(new CreateHoldRequest { Reference = reference, CustomerId = 1, Amount = amount }, Caller,
            CancellationToken.None);

    // ─── Validation ──────────────────────────────────────────────────────────

    public static TheoryData<string, PostLedgerEntryRequest> InvalidEntries => new()
    {
        { "blank reference",        new() { Reference = " ", CustomerId = 1, Amount = 1m } },
        { "reference too long",     new() { Reference = new string('r', LedgerService.MaxReferenceLength + 1), CustomerId = 1, Amount = 1m } },
        { "zero customer id",       new() { Reference = "r", CustomerId = 0, Amount = 1m } },
        { "zero amount",            new() { Reference = "r", CustomerId = 1, Amount = 0m } },
        { "amount above maximum",   new() { Reference = "r", CustomerId = 1, Amount = TransactionLimits.MaxAmount + 1m } },
        { "three decimals",         new() { Reference = "r", CustomerId = 1, Amount = 1.005m } },
        { "unknown type",           new() { Reference = "r", CustomerId = 1, Amount = 1m, Type = (TransactionType)99 } },
        { "description too long",   new() { Reference = "r", CustomerId = 1, Amount = 1m, Description = new string('d', 501) } },
    };

    [Theory]
    [MemberData(nameof(InvalidEntries))]
    public async Task PostEntry_WithAnInvalidRequest_IsRefusedAndMovesNoMoney(string because, PostLedgerEntryRequest request)
    {
        var result = await _sut.PostCreditAsync(request, Caller, CancellationToken.None);

        result.ErrorCode.Should().Be("INVALID_REQUEST", because);
        Balance(1).CurrentBalance.Should().Be(0m);
    }

    [Fact]
    public async Task PostEntry_AtTheLimits_IsAccepted()
    {
        var result = await _sut.PostCreditAsync(new PostLedgerEntryRequest
        {
            Reference   = new string('r', LedgerService.MaxReferenceLength),
            CustomerId  = 1,
            Amount      = TransactionLimits.MaxAmount,
            Description = new string('d', 500),
        }, Caller, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error);
    }

    [Fact]
    public async Task PostEntry_ForAnUnknownCustomer_IsNotFound()
    {
        var byId    = await _sut.PostCreditAsync(new PostLedgerEntryRequest { Reference = "a", CustomerId = 999, Amount = 1m }, Caller, default);
        var byLogin = await _sut.PostCreditAsync(new PostLedgerEntryRequest { Reference = "b", CustomerLoginName = "ghost", Amount = 1m }, Caller, default);

        byId.ErrorCode.Should().Be("NOT_FOUND");
        byLogin.ErrorCode.Should().Be("NOT_FOUND");
    }

    [Fact]
    public async Task PostDebit_ForASuspendedCustomer_IsRefusedButACreditIsNot()
    {
        var debit  = await _sut.PostDebitAsync(new PostLedgerEntryRequest { Reference = "d", CustomerId = 2, Amount = 1m }, Caller, default);
        var credit = await _sut.PostCreditAsync(new PostLedgerEntryRequest { Reference = "c", CustomerId = 2, Amount = 1m }, Caller, default);

        debit.ErrorCode.Should().Be("CUSTOMER_INACTIVE");
        credit.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task ReusedReference_ForAnotherKindOrCustomer_IsAConflict()
    {
        await _sut.PostDebitAsync(new PostLedgerEntryRequest { Reference = "used", CustomerId = 1, Amount = 5m }, Caller, default);

        var otherKind     = await _sut.PostCreditAsync(new PostLedgerEntryRequest { Reference = "used", CustomerId = 1, Amount = 5m }, Caller, default);
        var otherCustomer = await _sut.PostDebitAsync(new PostLedgerEntryRequest { Reference = "used", CustomerId = 2, Amount = 5m }, Caller, default);
        var vanished      = await _sut.PostDebitAsync(new PostLedgerEntryRequest { Reference = "used", CustomerId = 999, Amount = 5m }, Caller, default);

        otherKind.ErrorCode.Should().Be("REFERENCE_CONFLICT");
        otherCustomer.ErrorCode.Should().Be("REFERENCE_CONFLICT");
        vanished.ErrorCode.Should().Be("REFERENCE_CONFLICT");
        Balance(1).CurrentBalance.Should().Be(-5m);
    }

    [Fact]
    public async Task ALongCallerName_IsTruncatedToFitTheAuditColumns()
    {
        var caller = new string('s', 120);

        var result = await _sut.PostCreditAsync(new PostLedgerEntryRequest { Reference = "t", CustomerId = 1, Amount = 1m }, caller, default);

        result.IsSuccess.Should().BeTrue();
        using var fresh = NewContext();
        var operation = fresh.LedgerOperations.Single(o => o.Reference == "t");
        operation.Source.Should().HaveLength(50);
        operation.CreatedBy.Should().HaveLength(100);
        fresh.CustomerTransactions.Single(t => t.Reference == "t").EnteredBy.Should().HaveLength(100);
    }

    [Fact]
    public async Task GetByReference_ForAnUnknownReference_IsNotFound() =>
        (await _sut.GetByReferenceAsync("ghost", default)).ErrorCode.Should().Be("NOT_FOUND");

    // ─── Settle / release refusals ───────────────────────────────────────────

    [Theory]
    [InlineData("", 10)]
    [InlineData("  ", 10)]
    [InlineData("h1", 10.001)]
    public async Task Settle_WithAnInvalidRequest_IsRefused(string reference, decimal net)
    {
        await Hold("h1");

        var result = await _sut.SettleHoldAsync(reference, new SettleHoldRequest { NetAmount = net }, Caller, default);

        result.ErrorCode.Should().Be("INVALID_REQUEST");
        Balance(1).PendingWagerBalance.Should().Be(100m);
    }

    [Fact]
    public async Task Settle_AWinAboveTheSettlementMaximum_IsRefusedButTheMaximumIsAccepted()
    {
        await Hold("h2");

        var above = await _sut.SettleHoldAsync("h2", new SettleHoldRequest { NetAmount = LedgerService.MaxSettlementAmount + 0.01m }, Caller, default);
        var atMax = await _sut.SettleHoldAsync("h2", new SettleHoldRequest { NetAmount = LedgerService.MaxSettlementAmount }, Caller, default);

        above.ErrorCode.Should().Be("INVALID_REQUEST");
        atMax.IsSuccess.Should().BeTrue(atMax.Error);
    }

    [Fact]
    public async Task Settle_AReleasedHold_IsAnInvalidState()
    {
        await Hold("h1");
        await _sut.ReleaseHoldAsync("h1", Caller, default);

        var result = await _sut.SettleHoldAsync("h1", new SettleHoldRequest { NetAmount = 10m }, Caller, default);

        result.ErrorCode.Should().Be("INVALID_STATE");
    }

    [Fact]
    public async Task Settle_AnExactLossOfTheRisk_IsAllowed()
    {
        await Hold("h1", 100m);

        var result = await _sut.SettleHoldAsync("h1", new SettleHoldRequest { NetAmount = -100m }, Caller, default);

        result.IsSuccess.Should().BeTrue();
        Balance(1).CurrentBalance.Should().Be(-100m);
        Balance(1).PendingWagerBalance.Should().Be(0m);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Release_WithABlankReference_IsRefused(string reference) =>
        (await _sut.ReleaseHoldAsync(reference, Caller, default)).ErrorCode.Should().Be("INVALID_REQUEST");

    [Fact]
    public async Task Release_AnUnknownHold_IsNotFound() =>
        (await _sut.ReleaseHoldAsync("ghost", Caller, default)).ErrorCode.Should().Be("NOT_FOUND");

    [Fact]
    public async Task Release_Twice_IsAReplayThatReturnsTheMoneyOnce()
    {
        await Hold("h1", 100m);

        var first  = await _sut.ReleaseHoldAsync("h1", Caller, default);
        var second = await _sut.ReleaseHoldAsync("h1", Caller, default);

        first.Value!.IsReplay.Should().BeFalse();
        second.Value!.IsReplay.Should().BeTrue();
        Balance(1).PendingWagerBalance.Should().Be(0m);
        Balance(1).PendingWagerCount.Should().Be(0);
    }

    [Fact]
    public async Task Release_ASettledHold_IsAnInvalidState()
    {
        await Hold("h1");
        await _sut.SettleHoldAsync("h1", new SettleHoldRequest { NetAmount = 0m }, Caller, default);

        (await _sut.ReleaseHoldAsync("h1", Caller, default)).ErrorCode.Should().Be("INVALID_STATE");
    }

    [Fact]
    public async Task Release_NeverDrivesThePendingFiguresBelowZero()
    {
        await Hold("h1", 100m);
        var balance = Db.CustomerBalances.Single(b => b.CustomerId == 1);
        balance.PendingWagerBalance = 40m;   // drifted, e.g. corrected by hand
        balance.PendingWagerCount   = 0;
        Db.SaveChanges();
        Db.ChangeTracker.Clear();

        await _sut.ReleaseHoldAsync("h1", Caller, default);

        Balance(1).PendingWagerBalance.Should().Be(0m);
        Balance(1).PendingWagerCount.Should().Be(0);
    }

    [Fact]
    public async Task Settle_ADebitReferenceIsNotAHold()
    {
        await _sut.PostDebitAsync(new PostLedgerEntryRequest { Reference = "debit", CustomerId = 1, Amount = 5m }, Caller, default);

        (await _sut.SettleHoldAsync("debit", new SettleHoldRequest { NetAmount = 1m }, Caller, default))
            .ErrorCode.Should().Be("NOT_FOUND");
    }
}
