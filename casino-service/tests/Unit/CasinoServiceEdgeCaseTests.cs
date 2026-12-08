using CasinoService.Configuration;
using CasinoService.Data;
using CasinoService.Entities;
using CasinoService.Models.Requests;
using CasinoService.Services;
using Cog.ServiceDefaults.Ledger;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace CasinoService.Tests.Unit;

/// <summary>Registration, sessions, balances and both transfer flows beyond the happy path.</summary>
public class CasinoServiceEdgeCaseTests : IDisposable
{
    private const string Customer = "1001";
    private static readonly LedgerCustomer LedgerCustomerId = LedgerCustomer.ById(1001);

    private readonly string _databaseName = Guid.NewGuid().ToString();
    private readonly CasinoDbContext _db;
    private readonly Mock<ILiveDealerClient> _dealer = new();
    private readonly Mock<IAccountsLedgerClient> _ledger = new();
    private readonly Mock<IAccountsBalanceClient> _balances = new();
    private readonly CasinoOptions _options = new() { CasinoId = 2, LobbyBaseUrl = "https://lobby.test/enter", DefaultCountryCode = "CR", CustomerSource = "web" };

    public CasinoServiceEdgeCaseTests()
    {
        _db = NewContext();
        _dealer.Setup(d => d.GetBalanceAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LiveDealerBalanceResult(true, 80m, 5m, null, null));
    }

    public void Dispose() => _db.Dispose();

    private CasinoDbContext NewContext(params IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<CasinoDbContext>()
            .UseInMemoryDatabase(_databaseName).AddInterceptors(interceptors).Options);

    private Services.CasinoService Sut(CasinoDbContext? db = null) =>
        new(db ?? _db, _dealer.Object, _ledger.Object, _balances.Object, Options.Create(_options),
            NullLogger<Services.CasinoService>.Instance);

    private async Task RegisterAsync(int casinoId = 2)
    {
        _db.CasinoPlayers.Add(new CasinoPlayer { CustomerId = Customer, Nickname = "Tester", ExternalPlayerId = "ext", CasinoId = casinoId });
        await _db.SaveChangesAsync();
    }

    private static LiveDealerPlayerResult Player(string? nickname = "Vendor", string? externalId = "ext-9", string? ticket = "tk") =>
        new(true, Customer, nickname, ticket, externalId, 10m, 1m, 2m, null, null);

    private static LiveDealerTransferResult Transfer(string? transferReference = "tr", string? remoteReference = "rr") =>
        new(true, transferReference, remoteReference, null, null);

    private static LiveDealerTransferResult VendorError(string? code, string? description = "refused") =>
        new(false, null, null, code, description);

    private void Init(string action, LiveDealerTransferResult result) =>
        _dealer.Setup(d => d.InitTransferAsync(Customer, It.IsAny<decimal>(), action, It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(result);

    private void Confirm(string action, LiveDealerTransferResult result) =>
        _dealer.Setup(d => d.ConfirmTransferAsync(Customer, action, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(result);

    private void Debit(LedgerResult result) =>
        _ledger.Setup(l => l.DebitAsync(It.IsAny<string>(), It.IsAny<LedgerCustomer>(), It.IsAny<decimal>(),
                It.IsAny<LedgerEntryType>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(result);

    private void Credit(LedgerResult result) =>
        _ledger.Setup(l => l.CreditAsync(It.IsAny<string>(), It.IsAny<LedgerCustomer>(), It.IsAny<decimal>(),
                It.IsAny<LedgerEntryType>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(result);

    private void VerifyNoCredit() =>
        _ledger.Verify(l => l.CreditAsync(It.IsAny<string>(), It.IsAny<LedgerCustomer>(), It.IsAny<decimal>(),
            It.IsAny<LedgerEntryType>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);

    private CasinoTransaction OnlyTransaction() => _db.CasinoTransactions.AsNoTracking().Single();

    // ─── Registration ────────────────────────────────────────────────────────

    [Fact]
    public async Task Register_SendsTheConfiguredCountryAndSource_AndKeepsTheVendorsNickname()
    {
        _dealer.Setup(d => d.AddPlayerAsync(Customer, "Wanted", "CR", "10.0.0.1", "web", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Player(nickname: "Wanted_7"));

        var result = await Sut().RegisterPlayerAsync(Customer, new RegisterPlayerRequest("Wanted", "10.0.0.1"));

        result.Value!.Nickname.Should().Be("Wanted_7");
        result.Value.ExternalPlayerId.Should().Be("ext-9");
        _db.CasinoPlayers.Single().CasinoId.Should().Be(2);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task Register_WhenTheVendorReturnsNoNickname_KeepsTheRequestedOne(string? vendorNickname)
    {
        _dealer.Setup(d => d.AddPlayerAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Player(nickname: vendorNickname, externalId: null));

        var result = await Sut().RegisterPlayerAsync(Customer, new RegisterPlayerRequest("Wanted", "ip"));

        result.Value!.Nickname.Should().Be("Wanted");
        result.Value.ExternalPlayerId.Should().BeEmpty();
    }

    [Fact]
    public async Task Register_AVendorFailureWithoutDetails_StillHasACodeAndMessage()
    {
        _dealer.Setup(d => d.AddPlayerAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LiveDealerPlayerResult(false, null, null, null, null, 0, 0, 0, null, null));

        var result = await Sut().RegisterPlayerAsync(Customer, new RegisterPlayerRequest("Wanted", "ip"));

        result.ErrorCode.Should().Be("VENDOR_ERROR");
        result.Error.Should().Be("Live Dealer refused the request.");
    }

    [Fact]
    public async Task Register_AtAnotherCasino_IsANewPlayer()
    {
        await RegisterAsync(casinoId: 3);
        _dealer.Setup(d => d.AddPlayerAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Player());

        (await Sut().RegisterPlayerAsync(Customer, new RegisterPlayerRequest("Wanted", "ip"))).IsSuccess.Should().BeTrue();

        _db.CasinoPlayers.Select(p => p.CasinoId).Should().BeEquivalentTo([2, 3]);
    }

    /// <summary>Stands in for the unique index: while saving, another request registers the player first.</summary>
    private sealed class RacingRegistration(Func<Task> registerElsewhere, Exception failure) : SaveChangesInterceptor
    {
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
        {
            await registerElsewhere();
            throw failure;
        }
    }

    [Fact]
    public async Task Register_LosingARaceToTheSameCustomer_IsAlreadyRegistered_NotAnError()
    {
        _dealer.Setup(d => d.AddPlayerAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Player());
        await using var racing = NewContext(new RacingRegistration(() => RegisterAsync(), new DbUpdateException("duplicate key")));

        var result = await Sut(racing).RegisterPlayerAsync(Customer, new RegisterPlayerRequest("Wanted", "ip"));

        result.ErrorCode.Should().Be("ALREADY_REGISTERED");
    }

    [Fact]
    public async Task Register_ASaveFailureThatIsNotARace_IsRethrown()
    {
        _dealer.Setup(d => d.AddPlayerAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Player());
        await using var failing = NewContext(new RacingRegistration(() => Task.CompletedTask, new DbUpdateException("disk full")));

        var act = () => Sut(failing).RegisterPlayerAsync(Customer, new RegisterPlayerRequest("Wanted", "ip"));

        await act.Should().ThrowAsync<DbUpdateException>().WithMessage("disk full");
    }

    // ─── Session and balance ─────────────────────────────────────────────────

    [Fact]
    public async Task Session_ALoginFailure_IsPassedOn()
    {
        await RegisterAsync();
        _dealer.Setup(d => d.LoginAsync(Customer, "Tester", "ip", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LiveDealerPlayerResult(false, null, null, null, null, 0, 0, 0, "403", "Player suspended"));

        var result = await Sut().GetSessionAsync(Customer, "ip");

        result.ErrorCode.Should().Be("403");
        result.Error.Should().Be("Player suspended");
    }

    [Theory]
    [InlineData("a&b=c d", "https://lobby.test/enter?ticket=a%26b%3Dc%20d")]
    [InlineData(null, "https://lobby.test/enter?ticket=")]
    public async Task Session_TheTicketIsEscapedIntoTheLobbyUrl(string? ticket, string expectedUrl)
    {
        await RegisterAsync();
        _dealer.Setup(d => d.LoginAsync(Customer, "Tester", "ip", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Player(ticket: ticket));

        var session = (await Sut().GetSessionAsync(Customer, "ip")).Value!;

        session.LobbyUrl.Should().Be(expectedUrl);
        (session.Nickname, session.CasinoBalance, session.BonusBalance, session.Playthrough).Should().Be(("Tester", 10m, 1m, 2m));
    }

    [Fact]
    public async Task Balance_NotRegistered_AsksNobody()
    {
        (await Sut().GetBalanceAsync(Customer)).ErrorCode.Should().Be("NOT_REGISTERED");

        _balances.VerifyNoOtherCalls();
        _dealer.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Balance_CombinesTheAccountAndTheCasino()
    {
        await RegisterAsync();
        _balances.Setup(b => b.GetAvailableCreditAsync(1001, It.IsAny<CancellationToken>())).ReturnsAsync(250m);

        var balance = (await Sut().GetBalanceAsync(Customer)).Value!;

        (balance.AvailableBalance, balance.CasinoBalance, balance.BonusBalance).Should().Be((250m, 80m, 5m));
    }

    [Fact]
    public async Task Balance_AVendorFailure_IsAnError_NotZero()
    {
        await RegisterAsync();
        _balances.Setup(b => b.GetAvailableCreditAsync(1001, It.IsAny<CancellationToken>())).ReturnsAsync(250m);
        _dealer.Setup(d => d.GetBalanceAsync(Customer, "Tester", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LiveDealerBalanceResult(false, 0, 0, LiveDealerErrorCodes.NoResponse, null));

        var result = await Sut().GetBalanceAsync(Customer);

        result.ErrorCode.Should().Be(LiveDealerErrorCodes.NoResponse);
        result.Error.Should().Be("Live Dealer refused the request.");
    }

    // ─── Deposit ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task Deposit_NotRegistered_RecordsNothing()
    {
        (await Sut().DepositAsync(Customer, new TransferFundsRequest(10m))).ErrorCode.Should().Be("NOT_REGISTERED");

        _db.CasinoTransactions.Should().BeEmpty();
        _ledger.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(LedgerOutcome.Unavailable, null, "ACCOUNTS_UNAVAILABLE", "Accounts are unavailable; please retry.")]
    [InlineData(LedgerOutcome.Rejected, "Customer is inactive", "LEDGER_REJECTED", "Customer is inactive")]
    [InlineData(LedgerOutcome.Rejected, null, "LEDGER_REJECTED", "Deposit refused.")]
    public async Task Deposit_ARefusedDebit_RollsBack_WithoutTouchingTheVendor(
        LedgerOutcome outcome, string? error, string expectedCode, string expectedMessage)
    {
        await RegisterAsync();
        Debit(new LedgerResult(outcome, "X", error));

        var result = await Sut().DepositAsync(Customer, new TransferFundsRequest(10m));

        (result.ErrorCode, result.Error).Should().Be((expectedCode, expectedMessage));
        OnlyTransaction().Status.Should().Be(CasinoTransactionStatus.RolledBack);
        _dealer.Verify(d => d.InitTransferAsync(It.IsAny<string>(), It.IsAny<decimal>(), It.IsAny<string>(),
            It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Deposit_BuysWithTheDocumentNumber_AndAsksTheConfirmationQuestion()
    {
        await RegisterAsync();
        Debit(LedgerResult.Ok with { AvailableCredit = 90m });
        Init("BUY", Transfer());
        Confirm("BUY", Transfer("tr-final", "rr-final"));

        var result = await Sut().DepositAsync(Customer, new TransferFundsRequest(10m));

        result.Value.Should().Be(new Models.Responses.TransferResponse(true, 90m, 80m));
        var tx = OnlyTransaction();
        (tx.Status, tx.TransferReference, tx.RemoteReference).Should().Be((CasinoTransactionStatus.Completed, "tr-final", "rr-final"));
        tx.CompletedAt.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
        _dealer.Verify(d => d.InitTransferAsync(Customer, 10m, "BUY", tx.Id, "chip buy", It.IsAny<CancellationToken>()), Times.Once);
        _dealer.Verify(d => d.ConfirmTransferAsync(Customer, "BUY", "tr", "rr", true, It.IsAny<CancellationToken>()), Times.Once);
        _ledger.Verify(l => l.DebitAsync($"casino:deposit:{tx.Id}", LedgerCustomerId, 10m, LedgerEntryType.CasinoAdjustment,
            $"Casino chip buy #{tx.Id}", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Deposit_TheConfirmRefused_RefundsTheDebit()
    {
        await RegisterAsync();
        Debit(LedgerResult.Ok);
        Credit(LedgerResult.Ok);
        Init("BUY", Transfer());
        Confirm("BUY", VendorError("310", "Limit reached"));

        var result = await Sut().DepositAsync(Customer, new TransferFundsRequest(10m));

        (result.ErrorCode, result.Error).Should().Be(("310", "Limit reached"));
        var tx = OnlyTransaction();
        tx.Status.Should().Be(CasinoTransactionStatus.RolledBack);
        _ledger.Verify(l => l.CreditAsync($"casino:deposit:{tx.Id}:refund", LedgerCustomerId, 10m, LedgerEntryType.CasinoAdjustment,
            $"Casino chip buy #{tx.Id} reversed", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Deposit_NoAnswerToTheInit_IsSafeToRefund_BecauseNothingMoved()
    {
        await RegisterAsync();
        Debit(LedgerResult.Ok);
        Credit(LedgerResult.Ok);
        Init("BUY", VendorError(LiveDealerErrorCodes.NoResponse));

        var result = await Sut().DepositAsync(Customer, new TransferFundsRequest(10m));

        result.ErrorCode.Should().Be(LiveDealerErrorCodes.NoResponse);
        OnlyTransaction().Status.Should().Be(CasinoTransactionStatus.RolledBack);
        _dealer.Verify(d => d.ConfirmTransferAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
            It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Deposit_NoAnswerToTheConfirm_IsNotRefunded_AndWaitsForReconciliation()
    {
        await RegisterAsync();
        Debit(LedgerResult.Ok);
        Credit(LedgerResult.Ok);
        Init("BUY", Transfer());
        Confirm("BUY", VendorError(LiveDealerErrorCodes.NoResponse));

        var result = await Sut().DepositAsync(Customer, new TransferFundsRequest(10m));

        result.ErrorCode.Should().Be("TRANSFER_PENDING");
        result.Error.Should().Contain("still being confirmed");
        var tx = OnlyTransaction();
        (tx.Status, tx.TransferReference, tx.RemoteReference).Should().Be((CasinoTransactionStatus.Pending, "tr", "rr"));
        VerifyNoCredit();
    }

    [Fact]
    public async Task Deposit_AVendorRefusalWithoutDetails_HasACodeAndMessage()
    {
        await RegisterAsync();
        Debit(LedgerResult.Ok);
        Credit(LedgerResult.Ok);
        Init("BUY", Transfer(transferReference: null, remoteReference: null));
        Confirm("BUY", VendorError(null, null));

        var result = await Sut().DepositAsync(Customer, new TransferFundsRequest(10m));

        (result.ErrorCode, result.Error).Should().Be(("VENDOR_ERROR", "Live Dealer refused the request."));
        _dealer.Verify(d => d.ConfirmTransferAsync(Customer, "BUY", "", "", true, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Deposit_AnInitRefusalWithoutDetails_HasACodeAndMessage()
    {
        await RegisterAsync();
        Debit(LedgerResult.Ok);
        Credit(LedgerResult.Ok);
        Init("BUY", VendorError(null, null));

        var result = await Sut().DepositAsync(Customer, new TransferFundsRequest(10m));

        (result.ErrorCode, result.Error).Should().Be(("VENDOR_ERROR", "Live Dealer refused the request."));
    }

    [Fact]
    public async Task Deposit_WhenTheCasinoBalanceCannotBeReadAfterwards_StillSucceeds()
    {
        await RegisterAsync();
        Debit(LedgerResult.Ok);
        Init("BUY", Transfer());
        Confirm("BUY", Transfer(transferReference: null, remoteReference: null));
        _dealer.Setup(d => d.GetBalanceAsync(Customer, "Tester", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LiveDealerBalanceResult(false, 0, 0, LiveDealerErrorCodes.NoResponse, null));

        var result = await Sut().DepositAsync(Customer, new TransferFundsRequest(10m));

        result.Value.Should().Be(new Models.Responses.TransferResponse(true, 0m, 0m));
        var tx = OnlyTransaction();
        (tx.Status, tx.TransferReference, tx.RemoteReference).Should().Be((CasinoTransactionStatus.Completed, "tr", "rr"));
    }

    [Fact]
    public async Task Deposit_ACallerThatGoesAwayAfterTheDebit_DoesNotStopTheTransfer()
    {
        await RegisterAsync();
        using var caller = new CancellationTokenSource();
        _ledger.Setup(l => l.DebitAsync(It.IsAny<string>(), It.IsAny<LedgerCustomer>(), It.IsAny<decimal>(),
                It.IsAny<LedgerEntryType>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback(caller.Cancel)
            .ReturnsAsync(LedgerResult.Ok);
        _dealer.Setup(d => d.InitTransferAsync(Customer, 10m, "BUY", It.IsAny<int>(), It.IsAny<string>(),
                It.Is<CancellationToken>(ct => !ct.CanBeCanceled)))
            .ReturnsAsync(Transfer());
        _dealer.Setup(d => d.ConfirmTransferAsync(Customer, "BUY", "tr", "rr", true,
                It.Is<CancellationToken>(ct => !ct.CanBeCanceled)))
            .ReturnsAsync(Transfer());

        var result = await Sut().DepositAsync(Customer, new TransferFundsRequest(10m), caller.Token);

        result.IsSuccess.Should().BeTrue();
        OnlyTransaction().Status.Should().Be(CasinoTransactionStatus.Completed);
    }

    // ─── Withdrawal ──────────────────────────────────────────────────────────

    [Fact]
    public async Task Withdraw_NotRegistered_RecordsNothing()
    {
        (await Sut().WithdrawAsync(Customer, new TransferFundsRequest(10m))).ErrorCode.Should().Be("NOT_REGISTERED");

        _db.CasinoTransactions.Should().BeEmpty();
    }

    [Fact]
    public async Task Withdraw_SellsWithoutTheConfirmationQuestion_AndCreditsTheSale()
    {
        await RegisterAsync();
        Init("SALE", Transfer());
        Confirm("SALE", Transfer());
        Credit(LedgerResult.Ok);

        var result = await Sut().WithdrawAsync(Customer, new TransferFundsRequest(25m));

        result.Value.Should().Be(new Models.Responses.TransferResponse(true, 0m, 80m));
        var tx = OnlyTransaction();
        _dealer.Verify(d => d.InitTransferAsync(Customer, 25m, "SALE", tx.Id, "chip sale", It.IsAny<CancellationToken>()), Times.Once);
        _dealer.Verify(d => d.ConfirmTransferAsync(Customer, "SALE", "tr", "rr", false, It.IsAny<CancellationToken>()), Times.Once);
        _ledger.Verify(l => l.CreditAsync($"casino:withdrawal:{tx.Id}", LedgerCustomerId, 25m, LedgerEntryType.CasinoAdjustment,
            $"Casino chip sale #{tx.Id}", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Withdraw_TheConfirmRefused_RollsBack_AndCreditsNothing()
    {
        await RegisterAsync();
        Init("SALE", Transfer());
        Confirm("SALE", VendorError("320", "Chips in play"));

        var result = await Sut().WithdrawAsync(Customer, new TransferFundsRequest(25m));

        (result.ErrorCode, result.Error).Should().Be(("320", "Chips in play"));
        OnlyTransaction().Status.Should().Be(CasinoTransactionStatus.RolledBack);
        VerifyNoCredit();
    }

    [Fact]
    public async Task Withdraw_NoAnswerToTheConfirm_CreditsNothing_AndWaitsForReconciliation()
    {
        await RegisterAsync();
        Init("SALE", Transfer());
        Confirm("SALE", VendorError(LiveDealerErrorCodes.NoResponse));

        var result = await Sut().WithdrawAsync(Customer, new TransferFundsRequest(25m));

        result.ErrorCode.Should().Be("TRANSFER_PENDING");
        result.Error.Should().Contain("chip sale is still being confirmed");
        var tx = OnlyTransaction();
        (tx.Status, tx.TransferReference, tx.RemoteReference).Should().Be((CasinoTransactionStatus.Pending, "tr", "rr"));
        VerifyNoCredit();
    }

    [Fact]
    public async Task Withdraw_ACallerThatGoesAway_DoesNotStopTheCredit()
    {
        await RegisterAsync();
        using var caller = new CancellationTokenSource();
        _dealer.Setup(d => d.InitTransferAsync(Customer, 25m, "SALE", It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback(caller.Cancel)
            .ReturnsAsync(Transfer());
        Confirm("SALE", Transfer());
        _ledger.Setup(l => l.CreditAsync(It.IsAny<string>(), It.IsAny<LedgerCustomer>(), It.IsAny<decimal>(),
                It.IsAny<LedgerEntryType>(), It.IsAny<string?>(), It.Is<CancellationToken>(ct => !ct.CanBeCanceled)))
            .ReturnsAsync(LedgerResult.Ok with { AvailableCredit = 125m });

        var result = await Sut().WithdrawAsync(Customer, new TransferFundsRequest(25m), caller.Token);

        result.Value!.AvailableBalance.Should().Be(125m);
        OnlyTransaction().Status.Should().Be(CasinoTransactionStatus.Completed);
    }
}
