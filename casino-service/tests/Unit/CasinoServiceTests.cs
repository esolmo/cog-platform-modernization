using Xunit;
using CasinoService.Configuration;
using CasinoService.Data;
using CasinoService.Entities;
using CasinoService.Models.Requests;
using CasinoService.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Cog.ServiceDefaults.Ledger;
using Moq;

namespace CasinoService.Tests.Unit;

public class CasinoServiceTests
{
    private static CasinoDbContext CreateDb()
    {
        var opts = new DbContextOptionsBuilder<CasinoDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new CasinoDbContext(opts);
    }

    private static IOptions<CasinoOptions> DefaultOptions() =>
        Options.Create(new CasinoOptions { CasinoId = 2 });

    // ──────────────────────────────────────────────────────────────────────
    // RegisterPlayer
    // ──────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task RegisterPlayer_NewPlayer_ReturnsSuccess()
    {
        var db      = CreateDb();
        var dealer  = new Mock<ILiveDealerClient>();
        dealer.Setup(d => d.AddPlayerAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LiveDealerPlayerResult(
                Success: true, CustId: "1001", Nickname: "Tester",
                Ticket: "tok123", ExternalPlayerId: "ext-001",
                Balance: 0, BonusBalance: 0, Playthrough: 0,
                ErrorCode: null, ErrorDescription: null));

        var svc = CreateService(db, dealer);

        var result = await svc.RegisterPlayerAsync("1001",
            new RegisterPlayerRequest("Tester", "127.0.0.1"));

        result.IsSuccess.Should().BeTrue();
        result.Value!.Nickname.Should().Be("Tester");
        result.Value.ExternalPlayerId.Should().Be("ext-001");
        db.CasinoPlayers.Should().HaveCount(1);
    }

    [Fact]
    public async Task RegisterPlayer_AlreadyRegistered_ReturnsFailure()
    {
        var db = CreateDb();
        db.CasinoPlayers.Add(new CasinoPlayer
        {
            CustomerId = "1001", Nickname = "Existing",
            ExternalPlayerId = "ext-001", CasinoId = 2
        });
        await db.SaveChangesAsync();

        var svc = CreateService(db);

        var result = await svc.RegisterPlayerAsync("1001",
            new RegisterPlayerRequest("Duplicate", "127.0.0.1"));

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("ALREADY_REGISTERED");
    }

    [Fact]
    public async Task RegisterPlayer_ExternalApiFails_ReturnsFailure()
    {
        var db     = CreateDb();
        var dealer = new Mock<ILiveDealerClient>();

        dealer.Setup(d => d.AddPlayerAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LiveDealerPlayerResult(
                false, null, null, null, null, 0, 0, 0, "201", "Display name already exists"));

        var svc = CreateService(db, dealer);

        var result = await svc.RegisterPlayerAsync("1002",
            new RegisterPlayerRequest("Taken", "127.0.0.1"));

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("201");
        db.CasinoPlayers.Should().BeEmpty();
    }

    // ──────────────────────────────────────────────────────────────────────
    // GetSession
    // ──────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task GetSession_NotRegistered_ReturnsNotRegistered()
    {
        var db = CreateDb();
        var svc = CreateService(db);

        var result = await svc.GetSessionAsync("1999", "127.0.0.1");

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("NOT_REGISTERED");
    }

    [Fact]
    public async Task GetSession_RegisteredPlayer_ReturnsLobbyUrl()
    {
        var db = CreateDb();
        db.CasinoPlayers.Add(new CasinoPlayer
        {
            CustomerId = "1001", Nickname = "Tester",
            ExternalPlayerId = "ext-001", CasinoId = 2
        });
        await db.SaveChangesAsync();

        var dealer = new Mock<ILiveDealerClient>();
        dealer.Setup(d => d.LoginAsync("1001", "Tester", "127.0.0.1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LiveDealerPlayerResult(
                true, "1001", "Tester", "ticket-abc", "ext-001",
                100m, 0m, 0m, null, null));

        var opts = Options.Create(new CasinoOptions
        {
            CasinoId = 2,
            LobbyBaseUrl = "https://ittds.newland.cr/entrance/playervalid.php"
        });

        var svc = CreateService(db, dealer, options: opts);

        var result = await svc.GetSessionAsync("1001", "127.0.0.1");

        result.IsSuccess.Should().BeTrue();
        result.Value!.LobbyUrl.Should().Contain("ticket-abc");
        result.Value.CasinoBalance.Should().Be(100m);
    }

    // ──────────────────────────────────────────────────────────────────────
    // Deposit
    // ──────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Deposit_InsufficientFunds_NeverTouchesTheVendor()
    {
        var (db, dealer, ledger) = await RegisteredPlayerAsync();
        ledger.Setup(l => l.DebitAsync(It.IsAny<string>(), It.IsAny<LedgerCustomer>(), 100m,
                It.IsAny<LedgerEntryType>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LedgerResult(LedgerOutcome.InsufficientCredit, "INSUFFICIENT_CREDIT"));

        var result = await CreateService(db, dealer, ledger).DepositAsync("1001", new TransferFundsRequest(100m));

        result.ErrorCode.Should().Be("INSUFFICIENT_FUNDS");
        dealer.Verify(d => d.InitTransferAsync(It.IsAny<string>(), It.IsAny<decimal>(), It.IsAny<string>(),
            It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        db.CasinoTransactions.Single().Status.Should().Be(CasinoTransactionStatus.RolledBack);
    }

    [Fact]
    public async Task Deposit_Success_DebitsAccountThenBuysChips()
    {
        var (db, dealer, ledger) = await RegisteredPlayerAsync();
        ApproveDebits(ledger, availableAfter: 400m);
        VendorAccepts(dealer, "BUY");

        var result = await CreateService(db, dealer, ledger).DepositAsync("1001", new TransferFundsRequest(100m));

        result.IsSuccess.Should().BeTrue();
        result.Value!.AvailableBalance.Should().Be(400m);
        var tx = db.CasinoTransactions.Single();
        tx.Status.Should().Be(CasinoTransactionStatus.Completed);
        tx.DocumentNumber.Should().Be(tx.Id);
        ledger.Verify(l => l.DebitAsync($"casino:deposit:{tx.Id}", LedgerCustomer.ById(1001), 100m,
            LedgerEntryType.CasinoAdjustment, It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Deposit_VendorRefuses_RefundsTheDebit()
    {
        var (db, dealer, ledger) = await RegisteredPlayerAsync();
        ApproveDebits(ledger, availableAfter: 400m);
        ApproveCredits(ledger);
        dealer.Setup(d => d.InitTransferAsync("1001", 100m, "BUY", It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LiveDealerTransferResult(false, null, null, "500", "Vendor down"));

        var result = await CreateService(db, dealer, ledger).DepositAsync("1001", new TransferFundsRequest(100m));

        result.IsSuccess.Should().BeFalse();
        var tx = db.CasinoTransactions.Single();
        tx.Status.Should().Be(CasinoTransactionStatus.RolledBack);
        ledger.Verify(l => l.CreditAsync($"casino:deposit:{tx.Id}:refund", LedgerCustomer.ById(1001), 100m,
            LedgerEntryType.CasinoAdjustment, It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Deposit_VendorRefusesAndRefundFails_LeavesTransactionPendingForReconciliation()
    {
        var (db, dealer, ledger) = await RegisteredPlayerAsync();
        ApproveDebits(ledger, availableAfter: 400m);
        ledger.Setup(l => l.CreditAsync(It.IsAny<string>(), It.IsAny<LedgerCustomer>(), It.IsAny<decimal>(),
                It.IsAny<LedgerEntryType>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LedgerResult(LedgerOutcome.Unavailable));
        dealer.Setup(d => d.InitTransferAsync("1001", 100m, "BUY", It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LiveDealerTransferResult(false, null, null, "500", "Vendor down"));

        await CreateService(db, dealer, ledger).DepositAsync("1001", new TransferFundsRequest(100m));

        db.CasinoTransactions.Single().Status.Should().Be(CasinoTransactionStatus.Pending);
    }

    [Fact]
    public async Task Withdraw_Success_SellsChipsThenCreditsAccount()
    {
        var (db, dealer, ledger) = await RegisteredPlayerAsync();
        ApproveCredits(ledger, availableAfter: 650m);
        VendorAccepts(dealer, "SALE");

        var result = await CreateService(db, dealer, ledger).WithdrawAsync("1001", new TransferFundsRequest(50m));

        result.IsSuccess.Should().BeTrue();
        result.Value!.AvailableBalance.Should().Be(650m);
        var tx = db.CasinoTransactions.Single();
        tx.Status.Should().Be(CasinoTransactionStatus.Completed);
        ledger.Verify(l => l.CreditAsync($"casino:withdrawal:{tx.Id}", LedgerCustomer.ById(1001), 50m,
            LedgerEntryType.CasinoAdjustment, It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Withdraw_VendorRefuses_CreditsNothing()
    {
        var (db, dealer, ledger) = await RegisteredPlayerAsync();
        dealer.Setup(d => d.InitTransferAsync("1001", 50m, "SALE", It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LiveDealerTransferResult(false, null, null, "301", "No chips"));

        var result = await CreateService(db, dealer, ledger).WithdrawAsync("1001", new TransferFundsRequest(50m));

        result.ErrorCode.Should().Be("301");
        ledger.VerifyNoOtherCalls();
        db.CasinoTransactions.Single().Status.Should().Be(CasinoTransactionStatus.RolledBack);
    }

    [Fact]
    public async Task Withdraw_CreditFails_ReportsPendingSettlement_AndKeepsVendorReferences()
    {
        var (db, dealer, ledger) = await RegisteredPlayerAsync();
        ledger.Setup(l => l.CreditAsync(It.IsAny<string>(), It.IsAny<LedgerCustomer>(), It.IsAny<decimal>(),
                It.IsAny<LedgerEntryType>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LedgerResult(LedgerOutcome.Unavailable));
        VendorAccepts(dealer, "SALE");

        var result = await CreateService(db, dealer, ledger).WithdrawAsync("1001", new TransferFundsRequest(50m));

        result.ErrorCode.Should().Be("SETTLEMENT_PENDING");
        var tx = db.CasinoTransactions.Single();
        tx.Status.Should().Be(CasinoTransactionStatus.Pending);
        tx.TransferReference.Should().Be("tr-1");
    }

    [Fact]
    public async Task GetBalance_AccountsUnavailable_IsAnError_NotZero()
    {
        var (db, dealer, ledger) = await RegisteredPlayerAsync();
        var balances = new Mock<IAccountsBalanceClient>();
        balances.Setup(b => b.GetAvailableCreditAsync(1001, It.IsAny<CancellationToken>())).ReturnsAsync((decimal?)null);

        var result = await CreateService(db, dealer, ledger, balances).GetBalanceAsync("1001");

        result.ErrorCode.Should().Be("ACCOUNTS_UNAVAILABLE");
    }

    // ──────────────────────────────────────────────────────────────────────
    // Helpers
    // ──────────────────────────────────────────────────────────────────────

    private static Services.CasinoService CreateService(
        CasinoDbContext db,
        Mock<ILiveDealerClient>? dealer = null,
        Mock<IAccountsLedgerClient>? ledger = null,
        Mock<IAccountsBalanceClient>? balances = null,
        IOptions<CasinoOptions>? options = null) =>
        new(db,
            (dealer ?? new Mock<ILiveDealerClient>()).Object,
            (ledger ?? new Mock<IAccountsLedgerClient>()).Object,
            (balances ?? new Mock<IAccountsBalanceClient>()).Object,
            options ?? DefaultOptions(),
            NullLogger<Services.CasinoService>.Instance);

    private static async Task<(CasinoDbContext, Mock<ILiveDealerClient>, Mock<IAccountsLedgerClient>)> RegisteredPlayerAsync()
    {
        var db = CreateDb();
        db.CasinoPlayers.Add(new CasinoPlayer
        {
            CustomerId = "1001", Nickname = "Tester", ExternalPlayerId = "ext-001", CasinoId = 2
        });
        await db.SaveChangesAsync();

        var dealer = new Mock<ILiveDealerClient>();
        dealer.Setup(d => d.GetBalanceAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LiveDealerBalanceResult(true, 100m, 0m, null, null));
        return (db, dealer, new Mock<IAccountsLedgerClient>());
    }

    private static void VendorAccepts(Mock<ILiveDealerClient> dealer, string action)
    {
        dealer.Setup(d => d.InitTransferAsync(It.IsAny<string>(), It.IsAny<decimal>(), action, It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LiveDealerTransferResult(true, "tr-1", "rr-1", null, null));
        dealer.Setup(d => d.ConfirmTransferAsync(It.IsAny<string>(), action, "tr-1", "rr-1", It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LiveDealerTransferResult(true, "tr-1", "rr-1", null, null));
    }

    private static void ApproveDebits(Mock<IAccountsLedgerClient> ledger, decimal availableAfter) =>
        ledger.Setup(l => l.DebitAsync(It.IsAny<string>(), It.IsAny<LedgerCustomer>(), It.IsAny<decimal>(),
                It.IsAny<LedgerEntryType>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(LedgerResult.Ok with { AvailableCredit = availableAfter });

    private static void ApproveCredits(Mock<IAccountsLedgerClient> ledger, decimal availableAfter = 0m) =>
        ledger.Setup(l => l.CreditAsync(It.IsAny<string>(), It.IsAny<LedgerCustomer>(), It.IsAny<decimal>(),
                It.IsAny<LedgerEntryType>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(LedgerResult.Ok with { AvailableCredit = availableAfter });
}
