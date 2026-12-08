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
/// The customer operations <see cref="CustomerServiceTests"/> does not reach: balance, search
/// and scope, permissions, limits, settle figure, agent reassignment, free play, comments and
/// batch transactions, with their refusals and boundaries.
/// </summary>
public class CustomerServiceEdgeCaseTests : IDisposable
{
    private readonly ConcurrencyOnce   _concurrency = new();
    private readonly AccountsDbContext _db;
    private readonly CustomerService   _sut;

    public CustomerServiceEdgeCaseTests()
    {
        var options = new DbContextOptionsBuilder<AccountsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .AddInterceptors(_concurrency)
            .Options;

        _db  = new AccountsDbContext(options);
        _sut = new CustomerService(_db, NullLogger<CustomerService>.Instance);

        _db.Agents.AddRange(
            new Agent { Id = 1, LoginName = "agent01", CreditLimitMax = 10_000m, WagerLimitMax = 5_000m, CreatedBy = "seed" },
            new Agent { Id = 2, LoginName = "agent02", CreditLimitMax = 2_000m,  WagerLimitMax = 700m,   CreatedBy = "seed" });
        _db.SaveChanges();
    }

    public void Dispose() => _db.Dispose();

    /// <summary>Makes the next balance save lose a race, as when a wager hold commits first.</summary>
    private sealed class ConcurrencyOnce : SaveChangesInterceptor
    {
        public bool Armed { get; set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Armed)
            {
                Armed = false;
                throw new DbUpdateConcurrencyException("Another writer changed the balance first.");
            }
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    private async Task<int> CreateCustomer(
        string login, int agentId = 1, decimal creditLimit = 500m, string? alternateLogin = null)
    {
        var result = await _sut.CreateCustomerAsync(new CreateCustomerRequest
        {
            LoginName          = login,
            AlternateLoginName = alternateLogin,
            AgentId            = agentId,
            CreditLimit        = creditLimit,
            WagerLimit         = creditLimit / 2,
            HardCreditLimit    = creditLimit * 2,
            CreatedBy          = "test",
        }, CancellationToken.None);
        result.IsSuccess.Should().BeTrue(result.Error);
        _db.ChangeTracker.Clear();
        return result.Value!.Id;
    }

    private decimal StoredBalance(int customerId) =>
        _db.CustomerBalances.AsNoTracking().Single(b => b.CustomerId == customerId).CurrentBalance;

    // ─── Balance and look-ups ────────────────────────────────────────────────

    [Fact]
    public async Task GetBalance_ReportsLimitBalanceAndAvailableCredit()
    {
        var id = await CreateCustomer("player01", creditLimit: 800m);
        var balance = _db.CustomerBalances.Single(b => b.CustomerId == id);
        balance.CurrentBalance      = -100m;
        balance.PendingWagerBalance = 50m;
        _db.SaveChanges();

        var result = await _sut.GetBalanceAsync(id, CancellationToken.None);

        result.Value.Should().Be(new Models.Responses.CustomerBalanceResponse(800m, -100m, 650m));
    }

    [Fact]
    public async Task GetBalance_ForUnknownCustomer_ReturnsNotFound() =>
        (await _sut.GetBalanceAsync(999, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");

    [Fact]
    public async Task GetCustomerByLogin_ForUnknownLogin_ReturnsNotFound() =>
        (await _sut.GetCustomerByLoginAsync("nobody", CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");

    [Fact]
    public async Task GetCustomersByAgent_NormalizesPagingAndExcludesOtherAgents()
    {
        await CreateCustomer("b-player");
        await CreateCustomer("a-player");
        await CreateCustomer("elsewhere", agentId: 2);

        var result = await _sut.GetCustomersByAgentAsync(1, page: 0, pageSize: 0, CancellationToken.None);

        result.Value!.Page.Should().Be(1);
        result.Value.PageSize.Should().Be(25);
        result.Value.TotalCount.Should().Be(2);
        result.Value.Items.Select(c => c.LoginName).Should().Equal("a-player", "b-player");
        result.Value.Items.Should().OnlyContain(c => c.AgentLoginName == "agent01");
    }

    [Fact]
    public async Task GetCustomers_SearchesLoginAndAlternateLogin()
    {
        await CreateCustomer("smith01");
        await CreateCustomer("jones01", alternateLogin: "bigsmith");
        await CreateCustomer("brown01");

        var result = await _sut.GetCustomersAsync("smith", 1, 50, CancellationToken.None);

        result.Value!.Items.Select(c => c.LoginName).Should().Equal("jones01", "smith01");
        result.Value.TotalCount.Should().Be(2);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task GetCustomers_WithABlankSearch_ListsEveryone(string? search)
    {
        await CreateCustomer("one");
        await CreateCustomer("two", agentId: 2);

        var result = await _sut.GetCustomersAsync(search, 1, 50, CancellationToken.None);

        result.Value!.TotalCount.Should().Be(2);
    }

    [Fact]
    public async Task GetCustomers_WithAnAgentScope_HidesCustomersOutsideIt()
    {
        await CreateCustomer("mine");
        await CreateCustomer("theirs", agentId: 2);

        var scoped = await _sut.GetCustomersAsync(null, 1, 50, CancellationToken.None, new HashSet<int> { 1 });
        var empty  = await _sut.GetCustomersAsync(null, 1, 50, CancellationToken.None, new HashSet<int>());

        scoped.Value!.Items.Select(c => c.LoginName).Should().Equal("mine");
        empty.Value!.TotalCount.Should().Be(0, "an empty scope sees nobody, unlike no scope at all");
    }

    [Fact]
    public async Task GetCustomers_PastTheLastPage_IsEmptyButKeepsTheTotal()
    {
        await CreateCustomer("only");

        var result = await _sut.GetCustomersAsync(null, page: 5, pageSize: 10, CancellationToken.None);

        result.Value!.Items.Should().BeEmpty();
        result.Value.TotalCount.Should().Be(1);
    }

    // ─── Update, credit limits, suspend / activate ───────────────────────────

    [Fact]
    public async Task UpdateCustomer_WithEveryField_ChangesThemAll()
    {
        var id = await CreateCustomer("player01");

        var result = await _sut.UpdateCustomerAsync(id, new UpdateCustomerRequest
        {
            AlternateLoginName   = "alias",
            Email                = "p@example.test",
            Phone                = "555-0100",
            OddsFormat           = OddsFormat.Decimal,
            InstantActionEnabled = false,
            UpdatedBy            = "boss",
        }, CancellationToken.None);

        var c = result.Value!;
        c.AlternateLoginName.Should().Be("alias");
        c.Email.Should().Be("p@example.test");
        c.Phone.Should().Be("555-0100");
        c.OddsFormat.Should().Be("Decimal");
        c.InstantActionEnabled.Should().BeFalse();
        _db.Customers.AsNoTracking().Single(x => x.Id == id).UpdatedBy.Should().Be("boss");
    }

    [Fact]
    public async Task UpdateCustomer_WithNoFields_KeepsEverything()
    {
        var id = await CreateCustomer("player01", alternateLogin: "alias");

        var result = await _sut.UpdateCustomerAsync(id, new UpdateCustomerRequest { UpdatedBy = "boss" },
            CancellationToken.None);

        result.Value!.AlternateLoginName.Should().Be("alias");
        result.Value.OddsFormat.Should().Be("American");
        result.Value.InstantActionEnabled.Should().BeTrue();
    }

    [Fact]
    public async Task UpdateCustomer_ForUnknownCustomer_ReturnsNotFound() =>
        (await _sut.UpdateCustomerAsync(999, new UpdateCustomerRequest(), CancellationToken.None))
            .ErrorCode.Should().Be("NOT_FOUND");

    [Fact]
    public async Task UpdateCreditLimits_EqualToTheAgentMaximum_IsAllowed()
    {
        var id = await CreateCustomer("player01");

        var result = await _sut.UpdateCreditLimitsAsync(id,
            new UpdateCreditLimitRequest { CreditLimit = 10_000m, WagerLimit = 1m, HardCreditLimit = 3m },
            CancellationToken.None);

        result.Value!.Balance.CreditLimit.Should().Be(10_000m);
        result.Value.Balance.HardCreditLimit.Should().Be(3m);
    }

    [Fact]
    public async Task UpdateCreditLimits_ForUnknownCustomer_ReturnsNotFound() =>
        (await _sut.UpdateCreditLimitsAsync(999, new UpdateCreditLimitRequest(), CancellationToken.None))
            .ErrorCode.Should().Be("NOT_FOUND");

    [Fact]
    public async Task SuspendAndActivate_ForUnknownCustomer_ReturnNotFound()
    {
        (await _sut.SuspendCustomerAsync(999, "boss", CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
        (await _sut.ActivateCustomerAsync(999, "boss", CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
    }

    // ─── Permissions ─────────────────────────────────────────────────────────

    [Fact]
    public async Task GetPermissions_ForANewCustomer_HasEveryProductOnAndTheAccountUnlocked()
    {
        var id = await CreateCustomer("player01");

        var result = await _sut.GetPermissionsAsync(id, CancellationToken.None);

        var p = result.Value!;
        new[] { p.WebSportsEnabled, p.CallInEnabled, p.InternetEnabled, p.RacebookEnabled, p.CasinoEnabled,
                p.LotteryEnabled, p.LiveDealerEnabled, p.HorseEnabled, p.ParlayEnabled, p.TeaserEnabled,
                p.IfBetEnabled, p.ReverseEnabled, p.ReceiveAlerts }.Should().OnlyContain(on => on);
        p.AccountLocked.Should().BeFalse();
    }

    [Fact]
    public async Task GetPermissions_WithoutARow_ReturnsNotFound() =>
        (await _sut.GetPermissionsAsync(999, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");

    [Fact]
    public async Task UpdatePermissions_ChangesOnlyTheFlagsSent()
    {
        var id = await CreateCustomer("player01");

        var result = await _sut.UpdatePermissionsAsync(id,
            new UpdateCustomerPermissionsRequest { CasinoEnabled = false, AccountLocked = true, UpdatedBy = "boss" },
            CancellationToken.None);

        result.Value!.CasinoEnabled.Should().BeFalse();
        result.Value.AccountLocked.Should().BeTrue();
        result.Value.ParlayEnabled.Should().BeTrue();
        result.Value.UpdatedBy.Should().Be("boss");
    }

    [Fact]
    public async Task UpdatePermissions_WithEveryFlag_ChangesThemAll()
    {
        var id = await CreateCustomer("player01");

        var result = await _sut.UpdatePermissionsAsync(id, new UpdateCustomerPermissionsRequest
        {
            WebSportsEnabled = false, CallInEnabled = false, InternetEnabled = false, RacebookEnabled = false,
            CasinoEnabled = false, LotteryEnabled = false, LiveDealerEnabled = false, HorseEnabled = false,
            ParlayEnabled = false, TeaserEnabled = false, IfBetEnabled = false, ReverseEnabled = false,
            AccountLocked = true, ReceiveAlerts = false, UpdatedBy = "boss",
        }, CancellationToken.None);

        var p = result.Value!;
        new[] { p.WebSportsEnabled, p.CallInEnabled, p.InternetEnabled, p.RacebookEnabled, p.CasinoEnabled,
                p.LotteryEnabled, p.LiveDealerEnabled, p.HorseEnabled, p.ParlayEnabled, p.TeaserEnabled,
                p.IfBetEnabled, p.ReverseEnabled, p.ReceiveAlerts }.Should().OnlyContain(on => !on);
        p.AccountLocked.Should().BeTrue();
    }

    [Fact]
    public async Task UpdatePermissions_ForACustomerWithoutARow_CreatesOneFromTheDefaults()
    {
        _db.Customers.Add(new Customer
        {
            Id = 50, LoginName = "legacy", AgentId = 1, CreatedBy = "import",
            Balance = new CustomerBalance { CustomerId = 50 }, Limits = new CustomerLimits { CustomerId = 50 },
        });
        _db.SaveChanges();
        _db.ChangeTracker.Clear();

        var result = await _sut.UpdatePermissionsAsync(50,
            new UpdateCustomerPermissionsRequest { LotteryEnabled = false, UpdatedBy = "boss" }, CancellationToken.None);

        result.Value!.LotteryEnabled.Should().BeFalse();
        result.Value.CasinoEnabled.Should().BeTrue();
        (await _sut.GetPermissionsAsync(50, CancellationToken.None)).Value!.LotteryEnabled.Should().BeFalse();
    }

    [Fact]
    public async Task UpdatePermissions_ForUnknownCustomer_ReturnsNotFound() =>
        (await _sut.UpdatePermissionsAsync(999, new UpdateCustomerPermissionsRequest(), CancellationToken.None))
            .ErrorCode.Should().Be("NOT_FOUND");

    // ─── Wager / casino limits and settle figure ─────────────────────────────

    [Fact]
    public async Task UpdateWagerLimits_WithEveryField_ChangesThemAll()
    {
        var id = await CreateCustomer("player01");

        var result = await _sut.UpdateWagerLimitsAsync(id, new UpdateCustomerWagerLimitsRequest
        {
            MaxStraightWager = 1m, MaxParlayWager = 2m, MaxParlayPayout = 3m, MaxTeaserWager = 4m,
            MaxIfBetWager = 5m, MaxLotteryPick3 = 6m, MaxLotteryPick4 = 7m, MaxParlayLegs = 4, MinimumWager = 10,
            UpdatedBy = "boss",
        }, CancellationToken.None);

        var l = result.Value!;
        new[] { l.MaxStraightWager, l.MaxParlayWager, l.MaxParlayPayout, l.MaxTeaserWager, l.MaxIfBetWager,
                l.MaxLotteryPick3, l.MaxLotteryPick4 }.Should().Equal(1m, 2m, 3m, 4m, 5m, 6m, 7m);
        l.MaxParlayLegs.Should().Be(4);
        l.MinimumWager.Should().Be(10);
        l.CustomerId.Should().Be(id);
    }

    [Fact]
    public async Task UpdateWagerLimits_WithNoFields_KeepsTheDefaults()
    {
        var id = await CreateCustomer("player01");

        var result = await _sut.UpdateWagerLimitsAsync(id, new UpdateCustomerWagerLimitsRequest(), CancellationToken.None);

        result.Value!.MaxParlayLegs.Should().Be(8);
        result.Value.MinimumWager.Should().Be(5);
    }

    [Fact]
    public async Task GetLimits_ReturnWhatIsStored()
    {
        var id = await CreateCustomer("player01");
        await _sut.UpdateWagerLimitsAsync(id, new UpdateCustomerWagerLimitsRequest { MaxStraightWager = 250m, MaxParlayLegs = 6 },
            CancellationToken.None);
        await _sut.UpdateCasinoLimitsAsync(id, new UpdateCustomerCasinoLimitsRequest { CasinoCreditLimit = 75m },
            CancellationToken.None);
        _db.ChangeTracker.Clear();

        var wager  = await _sut.GetWagerLimitsAsync(id, CancellationToken.None);
        var casino = await _sut.GetCasinoLimitsAsync(id, CancellationToken.None);

        wager.Value!.MaxStraightWager.Should().Be(250m);
        wager.Value.MaxParlayLegs.Should().Be(6);
        wager.Value.MinimumWager.Should().Be(5, "untouched limits keep their stored value, not a form default");
        casino.Value!.CasinoCreditLimit.Should().Be(75m);
        casino.Value.CustomerId.Should().Be(id);
    }

    [Fact]
    public async Task GetLimits_ForUnknownCustomer_ReturnNotFound()
    {
        (await _sut.GetWagerLimitsAsync(999, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
        (await _sut.GetCasinoLimitsAsync(999, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
    }

    [Fact]
    public async Task UpdateWagerLimits_ForUnknownCustomer_ReturnsNotFound() =>
        (await _sut.UpdateWagerLimitsAsync(999, new UpdateCustomerWagerLimitsRequest(), CancellationToken.None))
            .ErrorCode.Should().Be("NOT_FOUND");

    [Fact]
    public async Task UpdateCasinoLimits_ChangesOnlyTheFieldsSent()
    {
        var id = await CreateCustomer("player01");

        var both = await _sut.UpdateCasinoLimitsAsync(id,
            new UpdateCustomerCasinoLimitsRequest { CasinoWagerLimit = 100m, CasinoCreditLimit = 200m }, CancellationToken.None);
        var one = await _sut.UpdateCasinoLimitsAsync(id,
            new UpdateCustomerCasinoLimitsRequest { CasinoWagerLimit = 150m }, CancellationToken.None);

        both.Value!.CasinoCreditLimit.Should().Be(200m);
        one.Value!.CasinoWagerLimit.Should().Be(150m);
        one.Value.CasinoCreditLimit.Should().Be(200m);
    }

    [Fact]
    public async Task UpdateCasinoLimits_ForUnknownCustomer_ReturnsNotFound() =>
        (await _sut.UpdateCasinoLimitsAsync(999, new UpdateCustomerCasinoLimitsRequest(), CancellationToken.None))
            .ErrorCode.Should().Be("NOT_FOUND");

    [Fact]
    public async Task SetSettleFigure_StoresTheFigure()
    {
        var id = await CreateCustomer("player01");

        var result = await _sut.SetSettleFigureAsync(id,
            new UpdateCustomerSettleFigureRequest { SettleFigure = -250m, UpdatedBy = "boss" }, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        _db.CustomerLimits.AsNoTracking().Single(l => l.CustomerId == id).SettleFigure.Should().Be(-250m);
    }

    [Fact]
    public async Task SetSettleFigure_ForUnknownCustomer_ReturnsNotFound() =>
        (await _sut.SetSettleFigureAsync(999, new UpdateCustomerSettleFigureRequest(), CancellationToken.None))
            .ErrorCode.Should().Be("NOT_FOUND");

    // ─── Reassign agent ──────────────────────────────────────────────────────

    [Fact]
    public async Task Reassign_KeepsTheCustomersLimitsByDefault()
    {
        var id = await CreateCustomer("player01", creditLimit: 1_000m);

        var result = await _sut.ReassignAgentAsync(id,
            new ReassignCustomerAgentRequest { NewAgentId = 2, UpdatedBy = "boss" }, CancellationToken.None);

        result.Value!.AgentId.Should().Be(2);
        result.Value.AgentLoginName.Should().Be("agent02");
        result.Value.Balance.CreditLimit.Should().Be(1_000m);
    }

    [Fact]
    public async Task Reassign_WithInheritance_TakesTheNewAgentsMaximums()
    {
        var id = await CreateCustomer("player01", creditLimit: 1_000m);

        var result = await _sut.ReassignAgentAsync(id,
            new ReassignCustomerAgentRequest { NewAgentId = 2, InheritAgentSettings = true }, CancellationToken.None);

        result.Value!.Balance.CreditLimit.Should().Be(2_000m);
        result.Value.Balance.WagerLimit.Should().Be(700m);
    }

    [Fact]
    public async Task Reassign_ToAnAgentWhoseMaximumIsBelowTheCustomersLimit_IsRefused()
    {
        var id = await CreateCustomer("player01", creditLimit: 2_000.01m);

        var result = await _sut.ReassignAgentAsync(id,
            new ReassignCustomerAgentRequest { NewAgentId = 2, InheritAgentSettings = true }, CancellationToken.None);

        result.ErrorCode.Should().Be("CREDIT_LIMIT_EXCEEDS_AGENT_MAX");
        _db.Customers.AsNoTracking().Single(c => c.Id == id).AgentId.Should().Be(1);
    }

    [Fact]
    public async Task Reassign_ForUnknownCustomerOrAgent_ReturnsTheMatchingCode()
    {
        var id = await CreateCustomer("player01");

        (await _sut.ReassignAgentAsync(999, new ReassignCustomerAgentRequest { NewAgentId = 2 }, CancellationToken.None))
            .ErrorCode.Should().Be("NOT_FOUND");
        (await _sut.ReassignAgentAsync(id, new ReassignCustomerAgentRequest { NewAgentId = 999 }, CancellationToken.None))
            .ErrorCode.Should().Be("AGENT_NOT_FOUND");
    }

    // ─── Free play ───────────────────────────────────────────────────────────

    [Fact]
    public async Task AwardFreePlay_AddsToTheBalanceAndTheHistoryNewestFirst()
    {
        var id = await CreateCustomer("player01");
        var expires = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        await _sut.AwardFreePlayAsync(id, new AwardFreePlayRequest { Amount = 25m, Description = "welcome", IssuedBy = "boss" },
            CancellationToken.None);
        var second = await _sut.AwardFreePlayAsync(id,
            new AwardFreePlayRequest { Amount = 10m, Description = "promo", IssuedBy = "boss", ExpiresAt = expires },
            CancellationToken.None);

        second.Value!.Amount.Should().Be(10m);
        second.Value.ExpiresAt.Should().Be(expires);
        second.Value.IsRedeemed.Should().BeFalse();
        _db.CustomerBalances.AsNoTracking().Single(b => b.CustomerId == id).FreePlayBalance.Should().Be(35m);

        var history = await _sut.GetFreePlayHistoryAsync(id, CancellationToken.None);
        history.Value!.Select(f => f.Description).Should().Equal("promo", "welcome");
    }

    [Fact]
    public async Task AwardFreePlay_WhenAnotherWriterWinsTheRace_RetriesAndCountsTheAwardOnce()
    {
        var id = await CreateCustomer("player01");
        _concurrency.Armed = true;

        var result = await _sut.AwardFreePlayAsync(id,
            new AwardFreePlayRequest { Amount = 25m, Description = "welcome", IssuedBy = "boss" }, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        _concurrency.Armed.Should().BeFalse("the first attempt hit the conflict");
        _db.CustomerBalances.AsNoTracking().Single(b => b.CustomerId == id).FreePlayBalance.Should().Be(25m);
        _db.CustomerFreePlays.Count().Should().Be(1);
    }

    [Fact]
    public async Task FreePlay_ForUnknownCustomer_ReturnsNotFound()
    {
        (await _sut.AwardFreePlayAsync(999, new AwardFreePlayRequest { Amount = 1m }, CancellationToken.None))
            .ErrorCode.Should().Be("NOT_FOUND");
        (await _sut.GetFreePlayHistoryAsync(999, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
    }

    [Fact]
    public async Task GetFreePlayHistory_WithNoAwards_IsEmpty()
    {
        var id = await CreateCustomer("player01");

        (await _sut.GetFreePlayHistoryAsync(id, CancellationToken.None)).Value.Should().BeEmpty();
    }

    // ─── Comments ────────────────────────────────────────────────────────────

    [Fact]
    public async Task Comments_HiddenFromAgentsAreLeftOutUnlessAskedFor()
    {
        var id = await CreateCustomer("player01");
        var agentNote = await _sut.AddCommentAsync(id,
            new AddCustomerCommentRequest { Body = "agent note", CreatedBy = "boss" }, CancellationToken.None);
        await _sut.AddCommentAsync(id,
            new AddCustomerCommentRequest { Body = "customer only", VisibleToAgent = false, VisibleToCustomer = true, CreatedBy = "boss" },
            CancellationToken.None);

        var agentView = await _sut.GetCommentsAsync(id, includeCustomerVisible: false, CancellationToken.None);
        var fullView  = await _sut.GetCommentsAsync(id, includeCustomerVisible: true, CancellationToken.None);

        agentNote.Value!.VisibleToAgent.Should().BeTrue();
        agentNote.Value.VisibleToCustomer.Should().BeFalse();
        agentView.Value!.Select(c => c.Body).Should().Equal("agent note");
        fullView.Value!.Should().HaveCount(2);
    }

    [Fact]
    public async Task Comments_ForUnknownCustomer_ReturnNotFound()
    {
        (await _sut.AddCommentAsync(999, new AddCustomerCommentRequest { Body = "x" }, CancellationToken.None))
            .ErrorCode.Should().Be("NOT_FOUND");
        (await _sut.GetCommentsAsync(999, true, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
        _db.CustomerComments.Should().BeEmpty();
    }

    // ─── Batch transactions ──────────────────────────────────────────────────

    private static BatchTransactionRequest Batch(params BatchTransactionItem[] items) =>
        new() { Transactions = [.. items], CreatedBy = "cashier" };

    private static BatchTransactionItem Line(int customerId, string type, decimal amount, string? note = null) =>
        new() { CustomerId = customerId, Type = type, Amount = amount, Note = note };

    [Fact]
    public async Task Batch_CreditsRaiseAndDebitsLowerTheBalanceInOrder()
    {
        var a = await CreateCustomer("alpha");
        var b = await CreateCustomer("bravo");

        var result = await _sut.BatchTransactionAsync(
            Batch(Line(a, "Credit", 100m, "deposit"), Line(a, "debit", 30m), Line(b, "DEBIT", 20m)),
            CancellationToken.None);

        result.Value.Should().Be(3);
        StoredBalance(a).Should().Be(70m);
        StoredBalance(b).Should().Be(-20m);

        var rows = _db.CustomerTransactions.AsNoTracking().Where(t => t.CustomerId == a).OrderBy(t => t.Id).ToList();
        rows.Select(t => (t.Code, t.BalanceBefore, t.BalanceAfter)).Should().Equal(
            (TransactionCode.Credit, 0m, 100m),
            (TransactionCode.Debit, 100m, 70m));
        rows[0].Description.Should().Be("deposit");
        rows.Should().OnlyContain(t => t.Type == TransactionType.ManualCorrection && t.EnteredBy == "cashier" && t.AgentId == 1);
    }

    [Fact]
    public async Task Batch_Empty_IsRefused() =>
        (await _sut.BatchTransactionAsync(Batch(), CancellationToken.None)).ErrorCode.Should().Be("EMPTY_BATCH");

    [Fact]
    public async Task Batch_WithUnknownCustomers_NamesThemAndChangesNothing()
    {
        var a = await CreateCustomer("alpha");

        var result = await _sut.BatchTransactionAsync(
            Batch(Line(a, "Credit", 10m), Line(901, "Credit", 10m), Line(902, "Debit", 10m)), CancellationToken.None);

        result.ErrorCode.Should().Be("CUSTOMERS_NOT_FOUND");
        result.Error.Should().Contain("901").And.Contain("902");
        StoredBalance(a).Should().Be(0m);
        _db.CustomerTransactions.Should().BeEmpty();
    }

    [Theory]
    [InlineData("Refund", 10, "INVALID_TYPE")]
    [InlineData("",       10, "INVALID_TYPE")]
    [InlineData("Credit",  0, "INVALID_AMOUNT")]
    [InlineData("Debit",  -5, "INVALID_AMOUNT")]
    public async Task Batch_WithOneBadLineAfterGoodOnes_ChangesNoBalance(string type, decimal amount, string code)
    {
        var a = await CreateCustomer("alpha");
        var b = await CreateCustomer("bravo");

        var result = await _sut.BatchTransactionAsync(
            Batch(Line(a, "Credit", 100m), Line(b, type, amount)), CancellationToken.None);

        result.ErrorCode.Should().Be(code);
        StoredBalance(a).Should().Be(0m);
        _db.Customers.Local.Should().BeEmpty("the good line was never applied, not even in memory");
        _db.CustomerTransactions.Should().BeEmpty();
    }

    [Fact]
    public async Task Batch_AboveTheMaximumAmount_IsRefused()
    {
        var a = await CreateCustomer("alpha");

        var atMax = await _sut.BatchTransactionAsync(Batch(Line(a, "Credit", TransactionLimits.MaxAmount)), CancellationToken.None);
        var above = await _sut.BatchTransactionAsync(Batch(Line(a, "Credit", TransactionLimits.MaxAmount + 0.01m)), CancellationToken.None);

        atMax.IsSuccess.Should().BeTrue();
        above.ErrorCode.Should().Be("INVALID_AMOUNT");
        StoredBalance(a).Should().Be(TransactionLimits.MaxAmount);
    }

    [Fact]
    public async Task Batch_WhenAnotherWriterWinsTheRace_RetriesFromTheFreshBalanceAndAppliesOnce()
    {
        var a = await CreateCustomer("alpha");
        _concurrency.Armed = true;

        var result = await _sut.BatchTransactionAsync(Batch(Line(a, "Credit", 40m)), CancellationToken.None);

        result.Value.Should().Be(1);
        _concurrency.Armed.Should().BeFalse("the first attempt hit the conflict");
        StoredBalance(a).Should().Be(40m);
        _db.CustomerTransactions.Count().Should().Be(1);
    }
}
