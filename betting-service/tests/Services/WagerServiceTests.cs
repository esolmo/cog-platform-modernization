using System.Security.Claims;
using BettingService.Data;
using BettingService.Models.Requests;
using BettingService.Services;
using Cog.Domain.Entities;
using Cog.ServiceDefaults.Ledger;
using Cog.ServiceDefaults.Security;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace BettingService.Tests.Services;

/// <summary>
/// Seed: master agent "master"(1) → agent "agent1"(2); unrelated agent "agent9"(9).
/// Customers: "cust1"(1, active) and "cust2"(2, suspended) under agent 2; "cust3"(3) under agent 9.
/// Game 1 starts tomorrow (period 1: spread −3.5/−110, ML −150/+130, total 47.5 −110/−110);
/// game 2 started an hour ago (period 2); game 3 offers no moneyline (period 3).
/// </summary>
public class WagerServiceTests : IDisposable
{
    private readonly BettingDbContext _db;
    private readonly FakeLedger _ledger = new();
    private readonly TestPrincipalAccessor _principal = new();
    private readonly WagerService _sut;

    public WagerServiceTests()
    {
        var options = new DbContextOptionsBuilder<BettingDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _db = new BettingDbContext(options);

        var mapper = new AutoMapper.MapperConfiguration(
            c => c.AddProfile<BettingService.Mapping.BettingMappingProfile>(),
            NullLoggerFactory.Instance
        ).CreateMapper();
        _sut = new WagerService(_db, mapper, _principal, new BettingAccessService(_db), _ledger,
            TimeProvider.System, NullLogger<WagerService>.Instance);

        _principal.SetAdmin();
        SeedTestData();
    }

    private static CreateWagerRequest Straight(int customerId = 1, decimal risk = 110m, int periodId = 1,
        WagerItemType type = WagerItemType.Spread, WagerSide side = WagerSide.Home, string? key = null) => new()
    {
        CustomerId = customerId, WagerType = WagerType.Straight, RiskAmount = risk, IdempotencyKey = key,
        Items = [new WagerItemRequest { GamePeriodId = periodId, ItemType = type, Side = side }]
    };

    // ── Placement & pricing ─────────────────────────────────────────────────

    [Fact]
    public async Task CreateWager_StraightBet_PricesFromLine_AndHoldsRisk()
    {
        var result = await _sut.CreateWagerAsync(Straight(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.RiskAmount.Should().Be(110m);
        result.Value.WinAmount.Should().Be(100m); // -110 line = win 100
        result.Value.WagerType.Should().Be(WagerType.Straight);
        var hold = _ledger.Holds.Should().ContainSingle().Subject;
        hold.Customer.Should().Be("cust1");
        hold.Amount.Should().Be(110m);
    }

    [Fact]
    public async Task CreateWager_Parlay_UsesEachLegsPrice_AndExcludesStake()
    {
        _db.LineSets.Add(new LineSet
        {
            Id = 4, GamePeriodId = 4, HomeMoneyLine = 150m, AwayMoneyLine = -170m, OfferingMoneyLine = true
        });
        _db.GamePeriods.Add(new GamePeriod { Id = 4, GameId = 4, PeriodDescription = "Full Game" });
        _db.Games.Add(new Game { Id = 4, SportTypeId = 1, HomeTeam = "C", AwayTeam = "D", GameDate = DateTime.UtcNow.AddDays(2) });
        await _db.SaveChangesAsync();

        var result = await _sut.CreateWagerAsync(new CreateWagerRequest
        {
            CustomerId = 1, WagerType = WagerType.Parlay, RiskAmount = 100m,
            Items =
            [
                new WagerItemRequest { GamePeriodId = 1, ItemType = WagerItemType.MoneyLine, Side = WagerSide.Away }, // +130 → 2.30
                new WagerItemRequest { GamePeriodId = 4, ItemType = WagerItemType.MoneyLine, Side = WagerSide.Home }  // +150 → 2.50
            ]
        }, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.WinAmount.Should().Be(475m); // 100 × (2.30 × 2.50 − 1)
    }

    [Theory]
    [InlineData(WagerType.Teaser)]
    [InlineData(WagerType.IfBet)]
    [InlineData(WagerType.Reverse)]
    public async Task CreateWager_UnpricedWagerTypes_AreRefused(WagerType type)
    {
        var request = Straight();
        request.WagerType = type;

        var result = await _sut.CreateWagerAsync(request, CancellationToken.None);

        result.ErrorCode.Should().Be("NOT_SUPPORTED");
        _ledger.Holds.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateWager_MarketNotOffered_IsRefused()
    {
        var result = await _sut.CreateWagerAsync(
            Straight(periodId: 3, type: WagerItemType.MoneyLine, side: WagerSide.Home), CancellationToken.None);

        result.ErrorCode.Should().Be("MARKET_NOT_OFFERED");
    }

    [Fact]
    public async Task CreateWager_SideNotMatchingMarket_IsRefused()
    {
        var result = await _sut.CreateWagerAsync(Straight(type: WagerItemType.Total, side: WagerSide.Home), CancellationToken.None);

        result.ErrorCode.Should().Be("MARKET_NOT_OFFERED");
    }

    [Fact]
    public async Task CreateWager_GameAlreadyStarted_IsRefused()
    {
        var result = await _sut.CreateWagerAsync(Straight(periodId: 2), CancellationToken.None);

        result.ErrorCode.Should().Be("GAME_STARTED");
        _ledger.Holds.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateWager_InactiveCustomer_ReturnsFailure()
    {
        var result = await _sut.CreateWagerAsync(Straight(customerId: 2, risk: 100m), CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("CUSTOMER_INACTIVE");
    }

    [Fact]
    public async Task CreateWager_InsufficientCredit_SavesNothing()
    {
        _ledger.NextHoldOutcome = LedgerOutcome.InsufficientCredit;

        var result = await _sut.CreateWagerAsync(Straight(), CancellationToken.None);

        result.ErrorCode.Should().Be("INSUFFICIENT_CREDIT");
        (await _db.Wagers.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task CreateWager_AccountsUnavailable_SavesNothing()
    {
        _ledger.NextHoldOutcome = LedgerOutcome.Unavailable;

        var result = await _sut.CreateWagerAsync(Straight(), CancellationToken.None);

        result.ErrorCode.Should().Be("ACCOUNTS_UNAVAILABLE");
        (await _db.Wagers.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task CreateWager_IdempotentKey_ReturnsSameWager_AndHoldsOnce()
    {
        var key = Guid.NewGuid().ToString();

        var first = await _sut.CreateWagerAsync(Straight(key: key), CancellationToken.None);
        var second = await _sut.CreateWagerAsync(Straight(key: key), CancellationToken.None);

        first.Value!.Id.Should().Be(second.Value!.Id);
        _ledger.Holds.Should().HaveCount(1);
    }

    [Fact]
    public async Task CreateWager_IdempotentKeyReusedForOtherCustomer_IsConflict()
    {
        var key = Guid.NewGuid().ToString();
        await _sut.CreateWagerAsync(Straight(key: key), CancellationToken.None);
        _db.Customers.Add(new Customer
        {
            Id = 4, LoginName = "cust4", PasswordHash = "*", FirstName = "A", LastName = "B", AgentId = 2
        });
        await _db.SaveChangesAsync();

        var result = await _sut.CreateWagerAsync(Straight(customerId: 4, key: key), CancellationToken.None);

        result.ErrorCode.Should().Be("IDEMPOTENCY_KEY_REUSED");
    }

    [Fact]
    public async Task CreateWager_SetsAgentFromCustomer_NotFromCaller()
    {
        var result = await _sut.CreateWagerAsync(Straight(), CancellationToken.None);

        (await _db.Wagers.SingleAsync(w => w.Id == result.Value!.Id)).AgentId.Should().Be(2);
    }

    // ── Authorization (finding #3) ──────────────────────────────────────────

    [Fact]
    public async Task Customer_CanWagerForSelf_ButNotForOthers()
    {
        _principal.Set("cust1", CogUserType.Customer, CogRoles.CustomerWeb);

        (await _sut.CreateWagerAsync(Straight(customerId: 1), CancellationToken.None)).IsSuccess.Should().BeTrue();
        (await _sut.CreateWagerAsync(Straight(customerId: 3), CancellationToken.None)).ErrorCode.Should().Be("FORBIDDEN");
    }

    [Fact]
    public async Task Agent_CanWagerForOwnCustomers_ButNotForAnotherAgents()
    {
        _principal.Set("master", CogUserType.Agent, CogRoles.MasterAgent);

        (await _sut.CreateWagerAsync(Straight(customerId: 1), CancellationToken.None)).IsSuccess.Should().BeTrue();
        (await _sut.CreateWagerAsync(Straight(customerId: 3), CancellationToken.None)).ErrorCode.Should().Be("FORBIDDEN");
    }

    [Fact]
    public async Task OtherCustomersWager_IsInvisible()
    {
        var created = await _sut.CreateWagerAsync(Straight(customerId: 3), CancellationToken.None);
        _principal.Set("cust1", CogUserType.Customer, CogRoles.CustomerWeb);

        (await _sut.GetWagerByIdAsync(created.Value!.Id, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
        (await _sut.GetWagersByCustomerAsync(3, 1, 25, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
    }

    [Fact]
    public async Task Agent_CannotListPendingWagersOfAgentOutsideHierarchy()
    {
        _principal.Set("agent1", CogUserType.Agent, CogRoles.Agent);

        (await _sut.GetPendingWagersByAgentAsync(2, 1, 25, CancellationToken.None)).IsSuccess.Should().BeTrue();
        (await _sut.GetPendingWagersByAgentAsync(9, 1, 25, CancellationToken.None)).ErrorCode.Should().Be("FORBIDDEN");
        (await _sut.GetGradedWagersAsync(1, null, 1, 25, CancellationToken.None)).ErrorCode.Should().Be("FORBIDDEN");
    }

    [Fact]
    public async Task EmployeeWithoutAdmin_CannotWager()
    {
        _principal.Set("lines", CogUserType.Employee, CogRoles.LinesManager);

        (await _sut.CreateWagerAsync(Straight(), CancellationToken.None)).ErrorCode.Should().Be("FORBIDDEN");
    }

    // ── Cancellation & grading move money ───────────────────────────────────

    [Fact]
    public async Task CancelWager_PendingWager_ReleasesHold()
    {
        var created = await _sut.CreateWagerAsync(
            Straight(risk: 50m, type: WagerItemType.MoneyLine, side: WagerSide.Away), CancellationToken.None);
        var cancelled = await _sut.CancelWagerAsync(created.Value!.Id, CancellationToken.None);

        cancelled.IsSuccess.Should().BeTrue();
        var wager = await _db.Wagers.FindAsync(created.Value.Id);
        wager!.Status.Should().Be(WagerStatus.Cancelled);
        _ledger.Released.Should().ContainSingle().Which.Should().Be(_ledger.Holds.Single().Reference);
    }

    [Fact]
    public async Task CancelWager_ByCustomer_IsForbidden()
    {
        var created = await _sut.CreateWagerAsync(Straight(), CancellationToken.None);
        _principal.Set("cust1", CogUserType.Customer, CogRoles.CustomerWeb);

        var result = await _sut.CancelWagerAsync(created.Value!.Id, CancellationToken.None);

        result.ErrorCode.Should().Be("FORBIDDEN");
    }

    [Fact]
    public async Task CancelWager_AlreadyCancelled_ReturnsFailure()
    {
        var created = await _sut.CreateWagerAsync(Straight(risk: 50m), CancellationToken.None);
        await _sut.CancelWagerAsync(created.Value!.Id, CancellationToken.None);
        var result = await _sut.CancelWagerAsync(created.Value.Id, CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("INVALID_STATE");
    }

    [Fact]
    public async Task GradeGame_SettlesEachWagerWithNetResult()
    {
        var winner = await _sut.CreateWagerAsync(Straight(risk: 110m, side: WagerSide.Home), CancellationToken.None);
        var loser  = await _sut.CreateWagerAsync(Straight(risk: 55m,  side: WagerSide.Away), CancellationToken.None);

        // Home −3.5 wins 30–20.
        var result = await _sut.GradeGameAsync(1, new GradeGameRequest
        {
            PeriodScores = [new PeriodScoreRequest { PeriodId = 1, HomeScore = 30, AwayScore = 20 }]
        }, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.LedgerSettlementFailures.Should().Be(0);
        _ledger.Settled.Should().BeEquivalentTo(new Dictionary<string, decimal>
        {
            [WagerService.LedgerReference(winner.Value!.TicketNumber!)] = 100m,
            [WagerService.LedgerReference(loser.Value!.TicketNumber!)]  = -55m
        });
    }

    [Fact]
    public async Task GradeGame_LedgerDown_ReportsFailures_AndRetrySettles()
    {
        var wager = await _sut.CreateWagerAsync(Straight(), CancellationToken.None);
        _ledger.SettleOutcome = LedgerOutcome.Unavailable;

        var graded = await _sut.GradeGameAsync(1, new GradeGameRequest
        {
            PeriodScores = [new PeriodScoreRequest { PeriodId = 1, HomeScore = 30, AwayScore = 20 }]
        }, CancellationToken.None);
        _ledger.SettleOutcome = LedgerOutcome.Success;
        var retry = await _sut.RetrySettlementAsync(wager.Value!.Id, CancellationToken.None);

        graded.Value!.LedgerSettlementFailures.Should().Be(1);
        retry.IsSuccess.Should().BeTrue();
        _ledger.Settled.Should().ContainSingle().Which.Value.Should().Be(100m);
    }

    [Fact]
    public void TicketNumber_FromIdempotencyKey_IsDeterministicPerCustomer()
    {
        WagerService.CreateTicketNumber(1, "k").Should().Be(WagerService.CreateTicketNumber(1, "k"));
        WagerService.CreateTicketNumber(1, "k").Should().NotBe(WagerService.CreateTicketNumber(2, "k"));
        WagerService.CreateTicketNumber(1, null).Should().HaveLength(32);
    }

    private void SeedTestData()
    {
        _db.SportTypes.Add(new SportType { Id = 1, Name = "Football", Code = "FB", DisplayOrder = 1 });

        _db.Games.AddRange(
            new Game { Id = 1, SportTypeId = 1, HomeTeam = "Team A", AwayTeam = "Team B", GameDate = DateTime.UtcNow.AddDays(1), Status = GameStatus.Upcoming },
            new Game { Id = 2, SportTypeId = 1, HomeTeam = "Team E", AwayTeam = "Team F", GameDate = DateTime.UtcNow.AddHours(-1), Status = GameStatus.Upcoming },
            new Game { Id = 3, SportTypeId = 1, HomeTeam = "Team G", AwayTeam = "Team H", GameDate = DateTime.UtcNow.AddDays(1), Status = GameStatus.Upcoming });

        _db.GamePeriods.AddRange(
            new GamePeriod { Id = 1, GameId = 1, PeriodDescription = "Full Game", PeriodNumber = 0 },
            new GamePeriod { Id = 2, GameId = 2, PeriodDescription = "Full Game", PeriodNumber = 0 },
            new GamePeriod { Id = 3, GameId = 3, PeriodDescription = "Full Game", PeriodNumber = 0 });

        _db.LineSets.AddRange(
            new LineSet
            {
                Id = 1, GamePeriodId = 1,
                Spread = -3.5m, SpreadJuice = -110m,
                HomeMoneyLine = -150m, AwayMoneyLine = 130m,
                Total = 47.5m, OverJuice = -110m, UnderJuice = -110m,
                OfferingSpread = true, OfferingMoneyLine = true, OfferingTotal = true
            },
            new LineSet { Id = 2, GamePeriodId = 2, Spread = -1m, SpreadJuice = -110m, OfferingSpread = true },
            new LineSet { Id = 3, GamePeriodId = 3, Spread = -2m, SpreadJuice = -110m, OfferingSpread = true, OfferingMoneyLine = false });

        _db.Agents.AddRange(
            new Agent { Id = 1, LoginName = "master", PasswordHash = "*", Name = "Master" },
            new Agent { Id = 2, LoginName = "agent1", PasswordHash = "*", Name = "Agent One", ParentAgentId = 1 },
            new Agent { Id = 9, LoginName = "agent9", PasswordHash = "*", Name = "Agent Nine" });

        _db.Customers.AddRange(
            new Customer { Id = 1, LoginName = "cust1", PasswordHash = "*", FirstName = "John", LastName = "Doe", AgentId = 2, Status = CustomerStatus.Active },
            new Customer { Id = 2, LoginName = "cust2", PasswordHash = "*", FirstName = "Jane", LastName = "Doe", AgentId = 2, Status = CustomerStatus.Suspended },
            new Customer { Id = 3, LoginName = "cust3", PasswordHash = "*", FirstName = "Jim",  LastName = "Roe", AgentId = 9, Status = CustomerStatus.Active });

        _db.SaveChanges();
    }

    public void Dispose() => _db.Dispose();
}

/// <summary>In-memory stand-in for accounts-service's ledger, idempotent by reference like the real one.</summary>
internal sealed class FakeLedger : IAccountsLedgerClient
{
    public List<(string Reference, string Customer, decimal Amount)> Holds { get; } = [];
    public List<string> Released { get; } = [];
    public Dictionary<string, decimal> Settled { get; } = [];
    public LedgerOutcome NextHoldOutcome { get; set; } = LedgerOutcome.Success;
    public LedgerOutcome SettleOutcome { get; set; } = LedgerOutcome.Success;

    public Task<LedgerResult> HoldAsync(string reference, LedgerCustomer customer, decimal amount, string? description, CancellationToken ct)
    {
        if (NextHoldOutcome != LedgerOutcome.Success)
            return Task.FromResult(new LedgerResult(NextHoldOutcome, NextHoldOutcome.ToString().ToUpperInvariant(), "refused"));
        if (Holds.All(h => h.Reference != reference))
            Holds.Add((reference, customer.LoginName ?? customer.Id.ToString()!, amount));
        return Task.FromResult(LedgerResult.Ok);
    }

    public Task<LedgerResult> SettleAsync(string reference, decimal netAmount, CancellationToken ct)
    {
        if (SettleOutcome != LedgerOutcome.Success)
            return Task.FromResult(new LedgerResult(SettleOutcome, "ACCOUNTS_UNAVAILABLE", "down"));
        Settled.TryAdd(reference, netAmount);
        return Task.FromResult(LedgerResult.Ok);
    }

    public Task<LedgerResult> ReleaseAsync(string reference, CancellationToken ct)
    {
        if (!Released.Contains(reference)) Released.Add(reference);
        return Task.FromResult(LedgerResult.Ok);
    }

    public Task<LedgerResult> DebitAsync(string reference, LedgerCustomer customer, decimal amount, LedgerEntryType type, string? description, CancellationToken ct) =>
        Task.FromResult(LedgerResult.Ok);

    public Task<LedgerResult> CreditAsync(string reference, LedgerCustomer customer, decimal amount, LedgerEntryType type, string? description, CancellationToken ct) =>
        Task.FromResult(LedgerResult.Ok);
}

internal sealed class TestPrincipalAccessor : ICurrentPrincipalAccessor
{
    public CogPrincipal Current { get; private set; } = CogPrincipal.FromClaims(null);

    public void SetAdmin() => Set("admin", CogUserType.Employee, CogRoles.Admin);

    public void Set(string loginName, CogUserType userType, string role) =>
        Current = CogPrincipal.FromClaims(new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(CogClaimTypes.Subject, "1"),
            new Claim(CogClaimTypes.LoginName, loginName),
            new Claim(CogClaimTypes.UserType, ((int)userType).ToString()),
            new Claim(CogClaimTypes.Role, role)
        ], "test")));
}
