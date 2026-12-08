using Cog.ServiceDefaults.Directory;
using System.Security.Claims;
using BettingService.Data;
using BettingService.Models.Requests;
using BettingService.Services;
using BettingService.Entities;
using Cog.ServiceDefaults.Ledger;
using Cog.ServiceDefaults.Security;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace BettingService.Tests.Services;

/// <summary>
/// Directory (accounts-service ids): master agent 1 → agent 2; unrelated agent 9.
/// Customers: "cust1"(1, active) and "cust2"(2, suspended) under agent 2; "cust3"(3) under agent 9.
/// Game 1 starts tomorrow (period 1: spread −3.5/−110, ML −150/+130, total 47.5 −110/−110);
/// game 2 started an hour ago (period 2); game 3 offers no moneyline (period 3).
/// </summary>
public partial class WagerServiceTests : IDisposable
{
    private readonly BettingDbContext _db;
    private readonly FakeLedger _ledger = new();
    private readonly FakeAccountsDirectory _directory = new();
    private readonly TestPrincipalAccessor _principal = new();
    private readonly WagerService _sut;
    private readonly DbContextOptions<BettingDbContext> _options;

    public WagerServiceTests()
    {
        _options = new DbContextOptionsBuilder<BettingDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _db = new BettingDbContext(_options);
        _sut = CreateService(_db);

        _principal.SetAdmin();
        SeedTestData();
    }

    /// <summary>A service on <paramref name="db"/>: another context on the same database is another request.</summary>
    private WagerService CreateService(BettingDbContext db)
    {
        var mapper = new AutoMapper.MapperConfiguration(
            c => c.AddProfile<BettingService.Mapping.BettingMappingProfile>(),
            NullLoggerFactory.Instance
        ).CreateMapper();
        return new WagerService(db, mapper, _principal,
            new BettingAccessService(_directory, NullLogger<BettingAccessService>.Instance), _ledger, _directory,
            TimeProvider.System, NullLogger<WagerService>.Instance);
    }

    private static GradeGameRequest Scores(params PeriodScoreRequest[] scores) => new() { PeriodScores = [.. scores] };

    private static PeriodScoreRequest Score(int periodId, int home, int away) =>
        new() { PeriodId = periodId, HomeScore = home, AwayScore = away };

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
        hold.Customer.Should().Be("1", "the hold names the accounts-service customer id");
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

    [Fact]
    public async Task CreateWager_AnUndefinedWagerType_IsRefused()
    {
        var request = Straight();
        request.WagerType = (WagerType)99;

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
        _directory.AddCustomer(4, "cust4", agentId: 2);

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
        _principal.Set("cust1", CogUserType.Customer, CogRoles.CustomerWeb, domainId: 1);

        (await _sut.CreateWagerAsync(Straight(customerId: 1), CancellationToken.None)).IsSuccess.Should().BeTrue();
        (await _sut.CreateWagerAsync(Straight(customerId: 3), CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND", "out of scope looks like unknown");
    }

    [Fact]
    public async Task Agent_CanWagerForOwnCustomers_ButNotForAnotherAgents()
    {
        _principal.Set("master", CogUserType.Agent, CogRoles.MasterAgent, domainId: 1);

        (await _sut.CreateWagerAsync(Straight(customerId: 1), CancellationToken.None)).IsSuccess.Should().BeTrue();
        (await _sut.CreateWagerAsync(Straight(customerId: 3), CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND", "out of scope looks like unknown");
    }

    [Fact]
    public async Task OtherCustomersWager_IsInvisible()
    {
        var created = await _sut.CreateWagerAsync(Straight(customerId: 3), CancellationToken.None);
        _principal.Set("cust1", CogUserType.Customer, CogRoles.CustomerWeb, domainId: 1);

        (await _sut.GetWagerByIdAsync(created.Value!.Id, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
        (await _sut.GetWagersByCustomerAsync(3, WagerListFilter.All, 1, 25, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
    }

    [Fact]
    public async Task Agent_CannotListPendingWagersOfAgentOutsideHierarchy()
    {
        _principal.Set("agent1", CogUserType.Agent, CogRoles.Agent, domainId: 2);

        (await _sut.GetPendingWagersByAgentAsync(2, 1, 25, CancellationToken.None)).IsSuccess.Should().BeTrue();
        (await _sut.GetPendingWagersByAgentAsync(9, 1, 25, CancellationToken.None)).ErrorCode.Should().Be("FORBIDDEN");
        (await _sut.GetGradedWagersAsync(1, null, 1, 25, CancellationToken.None)).ErrorCode.Should().Be("FORBIDDEN");
    }

    [Fact]
    public async Task EmployeeWithoutAdmin_CannotWager()
    {
        _principal.Set("lines", CogUserType.Employee, CogRoles.LinesManager);

        (await _sut.CreateWagerAsync(Straight(), CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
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
        _principal.Set("cust1", CogUserType.Customer, CogRoles.CustomerWeb, domainId: 1);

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
    public async Task CreateWager_RecordsThePointsOfEachLeg()
    {
        var spread = await _sut.CreateWagerAsync(Straight(type: WagerItemType.Spread, side: WagerSide.Away), CancellationToken.None);
        var total  = await _sut.CreateWagerAsync(Straight(type: WagerItemType.Total, side: WagerSide.Over), CancellationToken.None);
        var money  = await _sut.CreateWagerAsync(Straight(type: WagerItemType.MoneyLine, side: WagerSide.Home), CancellationToken.None);

        spread.Value!.Items.Single().PointsAtTimeOfWager.Should().Be(-3.5m, "the home team's spread, whichever side is bet");
        total.Value!.Items.Single().PointsAtTimeOfWager.Should().Be(47.5m);
        money.Value!.Items.Single().PointsAtTimeOfWager.Should().BeNull();
    }

    [Fact]
    public async Task GradeGame_UsesThePointsTheWagerWasPlacedAt_NotTheCurrentLine()
    {
        var home  = await _sut.CreateWagerAsync(Straight(risk: 110m, side: WagerSide.Home), CancellationToken.None);   // home −3.5
        var under = await _sut.CreateWagerAsync(Straight(risk: 110m, type: WagerItemType.Total, side: WagerSide.Under), CancellationToken.None); // under 47.5

        // The lines move after the wagers: home −7.5, total 57.5.
        var line = await _db.LineSets.SingleAsync(l => l.GamePeriodId == 1);
        line.Spread = -7.5m;
        line.Total  = 57.5m;
        await _db.SaveChangesAsync();

        // Home by 6, 54 points: −3.5 covers and 54 is over 47.5 (at the moved lines both would flip).
        var result = await _sut.GradeGameAsync(1, new GradeGameRequest
        {
            PeriodScores = [new PeriodScoreRequest { PeriodId = 1, HomeScore = 30, AwayScore = 24 }]
        }, CancellationToken.None);

        result.Value!.WagersWon.Should().Be(1);
        result.Value.WagersLost.Should().Be(1);
        _ledger.Settled[WagerService.LedgerReference(home.Value!.TicketNumber!)].Should().Be(100m);
        _ledger.Settled[WagerService.LedgerReference(under.Value!.TicketNumber!)].Should().Be(-110m);
    }

    [Fact]
    public async Task GradeGame_MissingScoreForAPeriodWithPendingWagers_IsRefused_AndChangesNothing()
    {
        _db.GamePeriods.Add(new GamePeriod { Id = 4, GameId = 1, PeriodDescription = "1st Half", PeriodNumber = 1 });
        _db.LineSets.Add(new LineSet { Id = 4, GamePeriodId = 4, Spread = -2m, SpreadJuice = -110m, OfferingSpread = true });
        await _db.SaveChangesAsync();
        await _sut.CreateWagerAsync(Straight(periodId: 1), CancellationToken.None);
        var firstHalf = await _sut.CreateWagerAsync(Straight(periodId: 4), CancellationToken.None);

        var result = await _sut.GradeGameAsync(1, new GradeGameRequest
        {
            PeriodScores = [new PeriodScoreRequest { PeriodId = 1, HomeScore = 30, AwayScore = 20 }]
        }, CancellationToken.None);

        result.ErrorCode.Should().Be("MISSING_SCORES");
        result.Error.Should().Contain("4");
        _db.ChangeTracker.Clear();
        (await _db.Games.SingleAsync(g => g.Id == 1)).Status.Should().Be(GameStatus.Upcoming, "the game can still be graded");
        (await _db.WagerItems.AllAsync(i => i.Status == WagerItemStatus.Pending)).Should().BeTrue();
        _ledger.Settled.Should().BeEmpty();

        var complete = await _sut.GradeGameAsync(1, new GradeGameRequest
        {
            PeriodScores =
            [
                new PeriodScoreRequest { PeriodId = 1, HomeScore = 30, AwayScore = 20 },
                new PeriodScoreRequest { PeriodId = 4, HomeScore = 14, AwayScore = 10 }
            ]
        }, CancellationToken.None);
        complete.Value!.WagersGraded.Should().Be(2);
        _ledger.Settled.Should().ContainKey(WagerService.LedgerReference(firstHalf.Value!.TicketNumber!));
    }

    [Fact]
    public async Task GradeGame_PeriodScoredTwice_IsRefused()
    {
        var result = await _sut.GradeGameAsync(1, new GradeGameRequest
        {
            PeriodScores =
            [
                new PeriodScoreRequest { PeriodId = 1, HomeScore = 30, AwayScore = 20 },
                new PeriodScoreRequest { PeriodId = 1, HomeScore = 20, AwayScore = 30 }
            ]
        }, CancellationToken.None);

        result.ErrorCode.Should().Be("INVALID_PERIOD");
    }

    [Fact]
    public async Task GradeGame_LegWithoutRecordedPoints_IsNoAction_AndReleasesTheHold()
    {
        // A wager placed before the points were recorded, on a line that had no spread.
        var wager = await _sut.CreateWagerAsync(Straight(), CancellationToken.None);
        (await _db.WagerItems.SingleAsync()).PointsAtTimeOfWager = null;
        await _db.SaveChangesAsync();

        await _sut.GradeGameAsync(1, new GradeGameRequest
        {
            PeriodScores = [new PeriodScoreRequest { PeriodId = 1, HomeScore = 30, AwayScore = 20 }]
        }, CancellationToken.None);

        _ledger.Released.Should().ContainSingle().Which.Should().Be(WagerService.LedgerReference(wager.Value!.TicketNumber!));
        _ledger.Settled.Should().BeEmpty();
    }

    [Fact]
    public async Task GradeGame_PeriodNotPlayed_IsNoAction_ReleasesItsStakes_AndGradesTheRest()
    {
        _db.GamePeriods.Add(new GamePeriod { Id = 4, GameId = 1, PeriodDescription = "2nd Half", PeriodNumber = 2 });
        _db.LineSets.Add(new LineSet { Id = 4, GamePeriodId = 4, Spread = -2m, SpreadJuice = -110m, OfferingSpread = true });
        await _db.SaveChangesAsync();
        var fullGame   = await _sut.CreateWagerAsync(Straight(periodId: 1), CancellationToken.None);
        var secondHalf = await _sut.CreateWagerAsync(Straight(periodId: 4), CancellationToken.None);

        // The game was called at half time: the full game result stands, the 2nd half never happened.
        var result = await _sut.GradeGameAsync(1, Scores(
            Score(1, 30, 20),
            new PeriodScoreRequest { PeriodId = 4, NoAction = true }), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.WagersWon.Should().Be(1);
        _ledger.Settled.Should().ContainSingle().Which.Key.Should().Be(WagerService.LedgerReference(fullGame.Value!.TicketNumber!));
        _ledger.Released.Should().ContainSingle().Which.Should().Be(WagerService.LedgerReference(secondHalf.Value!.TicketNumber!));
        var leg = await _db.WagerItems.SingleAsync(i => i.GamePeriodId == 4);
        leg.Status.Should().Be(WagerItemStatus.NoAction);
        leg.HomeScore.Should().BeNull();
        (await _db.Wagers.SingleAsync(w => w.Id == secondHalf.Value.Id)).Status.Should().Be(WagerStatus.NoAction);
    }

    [Theory]
    [InlineData(null, 20, false)]
    [InlineData(30, null, false)]
    [InlineData(-1, 20, false)]
    [InlineData(30, -3, false)]
    [InlineData(30, 20, true)]
    public async Task GradeGame_UnusableScore_IsRefused_AndChangesNothing(int? home, int? away, bool noAction)
    {
        await _sut.CreateWagerAsync(Straight(), CancellationToken.None);

        var result = await _sut.GradeGameAsync(1, Scores(
            new PeriodScoreRequest { PeriodId = 1, HomeScore = home, AwayScore = away, NoAction = noAction }), CancellationToken.None);

        result.ErrorCode.Should().Be("INVALID_SCORE");
        result.Error.Should().Contain("period 1");
        _db.ChangeTracker.Clear();
        (await _db.Games.SingleAsync(g => g.Id == 1)).Status.Should().Be(GameStatus.Upcoming);
        _ledger.Settled.Should().BeEmpty();
    }

    [Fact]
    public async Task GradeGame_TwoRequestsAtOnce_OnlyTheFirstIsSaved_AndSettled()
    {
        var wager = await _sut.CreateWagerAsync(Straight(), CancellationToken.None);
        // This request has read the game (not yet Final) when another one grades it first.
        (await _db.Games.FindAsync(1))!.Status.Should().Be(GameStatus.Upcoming);

        await using (var otherRequest = new BettingDbContext(_options))
        {
            var first = await CreateService(otherRequest).GradeGameAsync(1, Scores(Score(1, 30, 20)), CancellationToken.None);
            first.IsSuccess.Should().BeTrue();
        }

        var second = await _sut.GradeGameAsync(1, Scores(Score(1, 20, 30)), CancellationToken.None);

        second.ErrorCode.Should().Be("CONFLICT");
        _ledger.Settled.Should().ContainSingle()
            .Which.Value.Should().Be(100m, "the first grading (home won) is the only one settled");
        await using var check = new BettingDbContext(_options);
        (await check.Wagers.SingleAsync(w => w.Id == wager.Value!.Id)).Status.Should().Be(WagerStatus.Won,
            "the stored result is the first grading's, matching the money moved");
    }

    [Fact]
    public async Task GradeGame_ParlayCappedAtPlacement_SettlesTheCappedWin()
    {
        _directory.AddCustomer(1, "cust1", 2, limits: FakeAccountsDirectory.DefaultLimits with { MaxParlayPayout = 200m });
        var parlay = await _sut.CreateWagerAsync(new CreateWagerRequest
        {
            CustomerId = 1, WagerType = WagerType.Parlay, RiskAmount = 100m,
            Items =
            [
                new WagerItemRequest { GamePeriodId = 1, ItemType = WagerItemType.MoneyLine, Side = WagerSide.Away }, // +130
                new WagerItemRequest { GamePeriodId = 3, ItemType = WagerItemType.Spread,    Side = WagerSide.Home }  // −2 −110
            ]
        }, CancellationToken.None);
        parlay.Value!.WinAmount.Should().Be(200m, "339.09 to win, capped at the customer's 200");

        await _sut.GradeGameAsync(1, Scores(Score(1, 20, 30)), CancellationToken.None); // away wins
        await _sut.GradeGameAsync(3, Scores(Score(3, 30, 20)), CancellationToken.None); // home −2 covers

        _ledger.Settled[WagerService.LedgerReference(parlay.Value.TicketNumber!)].Should().Be(200m);
        (await _db.Wagers.SingleAsync(w => w.Id == parlay.Value.Id)).ActualPayout.Should().Be(300m);
    }

    // ── Agent line shades ───────────────────────────────────────────────────

    [Fact]
    public async Task CreateWager_CustomerOfAShadedAgent_IsPricedAtTheShadedLines()
    {
        // cust1 belongs to agent 2: home −4 (was −3.5), home ML −160 (was −150), total 48.5.
        _db.LineShades.Add(new LineShade
        {
            LineSetId = 1, AgentId = 2, SpreadAdjustment = -0.5m, HomeMoneyLineAdjustment = -10m, TotalAdjustment = 1m
        });
        await _db.SaveChangesAsync();

        var spread = await _sut.CreateWagerAsync(Straight(type: WagerItemType.Spread, side: WagerSide.Away), CancellationToken.None);
        var money  = await _sut.CreateWagerAsync(Straight(risk: 160m, type: WagerItemType.MoneyLine, side: WagerSide.Home), CancellationToken.None);
        var total  = await _sut.CreateWagerAsync(Straight(type: WagerItemType.Total, side: WagerSide.Over), CancellationToken.None);

        spread.Value!.Items.Single().PointsAtTimeOfWager.Should().Be(-4m);
        spread.Value.Items.Single().LineAtTimeOfWager.Should().Be(-110m, "juice is not shaded");
        money.Value!.Items.Single().LineAtTimeOfWager.Should().Be(-160m);
        money.Value.WinAmount.Should().Be(100m, "160 to win 100 at −160");
        total.Value!.Items.Single().PointsAtTimeOfWager.Should().Be(48.5m);
    }

    [Fact]
    public async Task CreateWager_AgentWithoutAShade_InheritsTheNearestAgentAboveIt()
    {
        // cust1 belongs to agent 2, under master 1. Only the master has a shade.
        _db.LineShades.Add(new LineShade { LineSetId = 1, AgentId = 1, SpreadAdjustment = -1m, HomeMoneyLineAdjustment = -20m });
        await _db.SaveChangesAsync();

        var inherited = await _sut.QuoteWagerAsync(Straight(risk: 170m, type: WagerItemType.MoneyLine), CancellationToken.None);
        inherited.Value!.Items.Single().LineAtTimeOfWager.Should().Be(-170m, "the master's −20 cents");

        // The agent's own shade beats its master's, whole: no spread move from the master either.
        _db.LineShades.Add(new LineShade { LineSetId = 1, AgentId = 2, HomeMoneyLineAdjustment = -5m });
        await _db.SaveChangesAsync();
        var own = await _sut.QuoteWagerAsync(Straight(), CancellationToken.None);
        own.Value!.Items.Single().PointsAtTimeOfWager.Should().Be(-3.5m);
        (await _sut.QuoteWagerAsync(Straight(type: WagerItemType.MoneyLine), CancellationToken.None))
            .Value!.Items.Single().LineAtTimeOfWager.Should().Be(-155m);
    }

    [Fact]
    public async Task CreateWager_WhenTheAgentTreeCannotBeRead_IsRefused_NotPricedWithoutItsShade()
    {
        _db.LineShades.Add(new LineShade { LineSetId = 1, AgentId = 1, HomeMoneyLineAdjustment = -20m });
        await _db.SaveChangesAsync();
        _directory.AncestryAvailable = false;

        (await _sut.QuoteWagerAsync(Straight(), CancellationToken.None)).ErrorCode.Should().Be("ACCOUNTS_UNAVAILABLE");
        (await _sut.CreateWagerAsync(Straight(), CancellationToken.None)).ErrorCode.Should().Be("ACCOUNTS_UNAVAILABLE");
        _ledger.Holds.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateWager_CustomerOfAnotherAgent_GetsThePostedLines()
    {
        _db.LineShades.Add(new LineShade { LineSetId = 1, AgentId = 9, SpreadAdjustment = -0.5m, HomeMoneyLineAdjustment = -10m });
        await _db.SaveChangesAsync();

        var spread = await _sut.CreateWagerAsync(Straight(), CancellationToken.None);   // cust1, agent 2
        var money  = await _sut.CreateWagerAsync(Straight(type: WagerItemType.MoneyLine), CancellationToken.None);

        spread.Value!.Items.Single().PointsAtTimeOfWager.Should().Be(-3.5m);
        money.Value!.Items.Single().LineAtTimeOfWager.Should().Be(-150m);
    }

    [Fact]
    public async Task QuoteWager_GivesTheShadedPrices_PlacingAcceptsExactlyThem_AndQuotingHoldsNothing()
    {
        _db.LineShades.Add(new LineShade { LineSetId = 1, AgentId = 2, SpreadAdjustment = -0.5m, HomeMoneyLineAdjustment = -10m });
        await _db.SaveChangesAsync();
        var request = Straight(risk: 160m, type: WagerItemType.MoneyLine, side: WagerSide.Home);

        var quote = await _sut.QuoteWagerAsync(request, CancellationToken.None);

        quote.IsSuccess.Should().BeTrue();
        quote.Value!.WinAmount.Should().Be(100m);
        quote.Value.Items.Single().LineAtTimeOfWager.Should().Be(-160m);
        _ledger.Holds.Should().BeEmpty("a quote places nothing");
        (await _db.Wagers.CountAsync()).Should().Be(0);

        var placed = await _sut.CreateWagerAsync(request, CancellationToken.None);
        placed.Value!.WinAmount.Should().Be(quote.Value.WinAmount);
        placed.Value.Items.Single().LineAtTimeOfWager.Should().Be(quote.Value.Items.Single().LineAtTimeOfWager);
    }

    [Fact]
    public async Task QuoteWager_RecordsThePointsOfShadedSpreads()
    {
        _db.LineShades.Add(new LineShade { LineSetId = 1, AgentId = 2, SpreadAdjustment = -0.5m });
        await _db.SaveChangesAsync();

        var quote = await _sut.QuoteWagerAsync(Straight(side: WagerSide.Away), CancellationToken.None);

        quote.Value!.Items.Single().PointsAtTimeOfWager.Should().Be(-4m);
    }

    [Theory]
    [InlineData(99, "NOT_FOUND")]          // unknown customer
    [InlineData(2,  "CUSTOMER_INACTIVE")]  // suspended
    public async Task QuoteWager_RefusesLikePlacing(int customerId, string errorCode)
    {
        var quote = await _sut.QuoteWagerAsync(Straight(customerId: customerId), CancellationToken.None);

        quote.ErrorCode.Should().Be(errorCode);
    }

    [Fact]
    public async Task QuoteWager_MarketNotOffered_IsRefused() =>
        (await _sut.QuoteWagerAsync(Straight(periodId: 3, type: WagerItemType.MoneyLine), CancellationToken.None))
            .ErrorCode.Should().Be("MARKET_NOT_OFFERED");

    [Fact]
    public async Task GradeGame_ShadedLeg_IsGradedAtTheShadedPoints()
    {
        _db.LineShades.Add(new LineShade { LineSetId = 1, AgentId = 2, SpreadAdjustment = -0.5m });
        await _db.SaveChangesAsync();
        var home = await _sut.CreateWagerAsync(Straight(side: WagerSide.Home), CancellationToken.None); // home −4

        // Home by 4: covers the posted −3.5, but pushes at the shaded −4.
        var result = await _sut.GradeGameAsync(1, Scores(Score(1, 24, 20)), CancellationToken.None);

        result.Value!.WagersPushed.Should().Be(1);
        _ledger.Settled[WagerService.LedgerReference(home.Value!.TicketNumber!)].Should().Be(0m);
    }

    // ── Teaser and if-bet grading (placement: WagerServiceTests.TeaserAndIfBet.cs) ──

    /// <summary>An if-bet of cust1: home −3.5 on game 1 (period 1), then home −2 on game 3 (period 3).</summary>
    private async Task<Wager> SeedIfBetAsync(bool continueOnPush = false)
    {
        var wager = new Wager
        {
            CustomerId = 1, AgentId = 2, CustomerLoginName = "cust1", WagerType = WagerType.IfBet,
            RiskAmount = 110m, WinAmount = 200m, TicketNumber = "IF1", ContinueOnPush = continueOnPush,
            Items =
            [
                new WagerItem { LegNumber = 1, GamePeriodId = 1, ItemType = WagerItemType.Spread, Side = WagerSide.Home,
                                LineAtTimeOfWager = -110m, PointsAtTimeOfWager = -3.5m, RiskAmount = 110m, WinAmount = 100m },
                new WagerItem { LegNumber = 2, GamePeriodId = 3, ItemType = WagerItemType.Spread, Side = WagerSide.Home,
                                LineAtTimeOfWager = -110m, PointsAtTimeOfWager = -2m, RiskAmount = 110m, WinAmount = 100m }
            ]
        };
        _db.Wagers.Add(wager);
        await _db.SaveChangesAsync();
        return wager;
    }

    [Fact]
    public async Task GradeGame_IfBetWhoseFirstLegLoses_IsSettledAtOnce_AndTheSecondLegIsNoAction()
    {
        var wager = await SeedIfBetAsync();

        var result = await _sut.GradeGameAsync(1, Scores(Score(1, 20, 30)), CancellationToken.None);

        result.Value!.WagersLost.Should().Be(1);
        _ledger.Settled[WagerService.LedgerReference("IF1")].Should().Be(-110m);
        _db.ChangeTracker.Clear();
        var legs = await _db.WagerItems.Where(i => i.WagerId == wager.Id).OrderBy(i => i.LegNumber).ToListAsync();
        legs.Select(l => l.Status).Should().Equal(WagerItemStatus.Lost, WagerItemStatus.NoAction);
    }

    [Fact]
    public async Task GradeGame_IfBetWhoseFirstLegWins_WaitsForTheSecondGame()
    {
        await SeedIfBetAsync();

        await _sut.GradeGameAsync(1, Scores(Score(1, 30, 20)), CancellationToken.None);
        _ledger.Settled.Should().BeEmpty("the second leg is still to play");

        await _sut.GradeGameAsync(3, Scores(Score(3, 20, 30)), CancellationToken.None);   // second leg loses
        _ledger.Settled[WagerService.LedgerReference("IF1")].Should().Be(-10m, "won 100, then lost 110");
    }

    [Fact]
    public async Task GradeGame_Teaser_IsGradedAtItsTeasedPoints_AndPaidFromItsPayCard()
    {
        // A 2-team 6-point teaser: home −3.5 teased to +2.5 (game 1), home −2 teased to +4 (game 3).
        _db.Wagers.Add(new Wager
        {
            CustomerId = 1, AgentId = 2, CustomerLoginName = "cust1", WagerType = WagerType.Teaser,
            RiskAmount = 110m, WinAmount = 100m, TicketNumber = "TZ1",
            Teaser = new TeaserTerms
            {
                Ties = TeaserTieRule.Push,
                PayCard = [new TeaserPayout { Legs = 2, Price = -110m }, new TeaserPayout { Legs = 3, Price = 160m }]
            },
            Items =
            [
                new WagerItem { LegNumber = 1, GamePeriodId = 1, ItemType = WagerItemType.Spread, Side = WagerSide.Home,
                                LineAtTimeOfWager = -110m, PointsAtTimeOfWager = 2.5m },
                new WagerItem { LegNumber = 2, GamePeriodId = 3, ItemType = WagerItemType.Spread, Side = WagerSide.Home,
                                LineAtTimeOfWager = -110m, PointsAtTimeOfWager = 4m }
            ]
        });
        await _db.SaveChangesAsync();

        // Home loses by 2 in game 1 (covers +2.5) and by 3 in game 3 (covers +4).
        await _sut.GradeGameAsync(1, Scores(Score(1, 18, 20)), CancellationToken.None);
        await _sut.GradeGameAsync(3, Scores(Score(3, 17, 20)), CancellationToken.None);

        _ledger.Settled[WagerService.LedgerReference("TZ1")].Should().Be(100m);
    }

    [Fact]
    public async Task GradeGame_WagerSpanningGamesGradedAtTheSameTime_IsGradedByTheLastToSave()
    {
        // A parlay on game 1 (period 1) and game 3 (period 3).
        var parlay = await _sut.CreateWagerAsync(new CreateWagerRequest
        {
            CustomerId = 1, WagerType = WagerType.Parlay, RiskAmount = 100m,
            Items =
            [
                new WagerItemRequest { GamePeriodId = 1, ItemType = WagerItemType.Spread, Side = WagerSide.Home },
                new WagerItemRequest { GamePeriodId = 3, ItemType = WagerItemType.Spread, Side = WagerSide.Home }
            ]
        }, CancellationToken.None);
        // This request has read the parlay with both legs pending ...
        (await _db.WagerItems.Where(i => i.WagerId == parlay.Value!.Id).ToListAsync())
            .Should().OnlyContain(i => i.Status == WagerItemStatus.Pending);

        // ... when another request grades game 3, sees game 1's leg pending, and skips the parlay.
        await using (var otherRequest = new BettingDbContext(_options))
        {
            var other = await CreateService(otherRequest).GradeGameAsync(3, Scores(Score(3, 30, 20)), CancellationToken.None);
            other.Value!.WagersGraded.Should().Be(0);
        }

        // This request still reads game 3's leg as pending, but its second pass re-reads it.
        var result = await _sut.GradeGameAsync(1, Scores(Score(1, 30, 20)), CancellationToken.None);

        result.Value!.WagersWon.Should().Be(1);
        _ledger.Settled[WagerService.LedgerReference(parlay.Value!.TicketNumber!)].Should().Be(parlay.Value.WinAmount);
    }

    [Fact]
    public async Task GradeGame_NoActionWagers_AreCountedAsNoAction_NotLost()
    {
        await _sut.CreateWagerAsync(Straight(), CancellationToken.None);
        (await _db.WagerItems.SingleAsync()).PointsAtTimeOfWager = null;
        await _db.SaveChangesAsync();

        var result = await _sut.GradeGameAsync(1, Scores(Score(1, 30, 20)), CancellationToken.None);

        result.Value!.WagersNoAction.Should().Be(1);
        result.Value.WagersLost.Should().Be(0);
        result.Value.WagersGraded.Should().Be(1);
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

    // ── accounts-service directory (finding #20, phase 2) ────────────────────

    [Fact]
    public async Task CreateWager_RecordsAccountsIdsAndLoginSnapshot()
    {
        var result = await _sut.CreateWagerAsync(Straight(), CancellationToken.None);

        var wager = await _db.Wagers.SingleAsync(w => w.Id == result.Value!.Id);
        (wager.CustomerId, wager.AgentId, wager.CustomerLoginName).Should().Be((1, 2, "cust1"));
        result.Value!.CustomerLoginName.Should().Be("cust1");
    }

    [Fact]
    public async Task CreateWager_UnknownCustomer_IsNotFound() =>
        (await _sut.CreateWagerAsync(Straight(customerId: 404), CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");

    [Fact]
    public async Task CreateWager_DirectoryDown_FailsWith503_AndHoldsNothing()
    {
        _directory.Available = false;

        var result = await _sut.CreateWagerAsync(Straight(), CancellationToken.None);

        result.ErrorCode.Should().Be("ACCOUNTS_UNAVAILABLE");
        _ledger.Holds.Should().BeEmpty();
    }

    [Fact]
    public async Task AgentQueries_DirectoryDown_Fail503_NotForbiddenOrEmpty()
    {
        var created = await _sut.CreateWagerAsync(Straight(), CancellationToken.None);
        _principal.Set("agent1", CogUserType.Agent, CogRoles.Agent, domainId: 2);
        _directory.Available = false;

        (await _sut.GetPendingWagersByAgentAsync(2, 1, 25, CancellationToken.None)).ErrorCode.Should().Be("ACCOUNTS_UNAVAILABLE");
        (await _sut.GetWagerByIdAsync(created.Value!.Id, CancellationToken.None)).ErrorCode.Should().Be("ACCOUNTS_UNAVAILABLE");
        (await _sut.CancelWagerAsync(created.Value.Id, CancellationToken.None)).ErrorCode.Should().Be("ACCOUNTS_UNAVAILABLE");
    }

    [Fact]
    public async Task Customer_ReadsOwnWagers_WithoutCallingTheDirectory()
    {
        await _sut.CreateWagerAsync(Straight(), CancellationToken.None);
        _principal.Set("cust1", CogUserType.Customer, CogRoles.CustomerWeb, domainId: 1);
        _directory.Available = false;

        var result = await _sut.GetWagersByCustomerAsync(1, WagerListFilter.All, 1, 25, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task AgentTokenWithoutAccountsLink_SeesNothing()
    {
        _principal.Set("unlinked", CogUserType.Agent, CogRoles.Agent);   // no domain_id

        (await _sut.CreateWagerAsync(Straight(), CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
    }

    [Fact]
    public async Task CustomerMovedToAnotherAgent_IsListedForTheNewAgent()
    {
        await _sut.CreateWagerAsync(Straight(), CancellationToken.None);
        _directory.MoveCustomer(1, newAgentId: 9);
        _principal.Set("agent9", CogUserType.Agent, CogRoles.Agent, domainId: 9);

        (await _sut.GetWagersByCustomerAsync(1, WagerListFilter.All, 1, 25, CancellationToken.None)).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task CustomerMovedToAnotherAgent_NewAgentGainsAccess_OldAgentLosesIt()
    {
        var created = (await _sut.CreateWagerAsync(Straight(), CancellationToken.None)).Value!;   // placed under agent 2
        _directory.MoveCustomer(1, newAgentId: 9);

        _principal.Set("agent2", CogUserType.Agent, CogRoles.Agent, domainId: 2);
        (await _sut.GetWagerByIdAsync(created.Id, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
        (await _sut.CancelWagerAsync(created.Id, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND",
            "an agent that lost the customer must not release its holds");

        _principal.Set("agent9", CogUserType.Agent, CogRoles.Agent, domainId: 9);
        (await _sut.GetWagerByIdAsync(created.Id, CancellationToken.None)).IsSuccess.Should().BeTrue();
        (await _sut.CancelWagerAsync(created.Id, CancellationToken.None)).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task CancelWager_ByAgent_DirectoryDown_Returns503()
    {
        var created = (await _sut.CreateWagerAsync(Straight(), CancellationToken.None)).Value!;
        _principal.Set("agent2", CogUserType.Agent, CogRoles.Agent, domainId: 2);
        _directory.Available = false;

        (await _sut.CancelWagerAsync(created.Id, CancellationToken.None)).ErrorCode.Should().Be("ACCOUNTS_UNAVAILABLE");
    }

    [Fact]
    public void EverySupportedWagerType_HasAMaximum()
    {
        var limits = new DirectoryWagerLimits(1m, 1m, 0m, 8, 1m, 1m, 0m);
        foreach (var type in WagerPricing.SupportedWagerTypes)
        {
            var request = new CreateWagerRequest
            {
                CustomerId = 1, WagerType = type, RiskAmount = 2m,
                Items = [new WagerItemRequest { GamePeriodId = 1 }, new WagerItemRequest { GamePeriodId = 2 }]
            };
            WagerService.ValidateWagerLimits(limits, request).ErrorCode.Should().Be("LIMIT_EXCEEDED",
                $"{type} is supported, so it needs a maximum (accounts-service has none for reverses yet)");
        }
    }

    [Fact]
    public async Task CustomerWithoutLimits_IsUnrestricted()
    {
        _directory.AddCustomer(5, "nolimits", agentId: 2, noLimits: true);

        (await _sut.CreateWagerAsync(Straight(customerId: 5, risk: 1m), CancellationToken.None)).IsSuccess.Should().BeTrue();
    }

    [Theory]
    [InlineData(500, 501, "LIMIT_EXCEEDED")]
    [InlineData(0, 100000, null)]          // 0 = no limit, as betting has always read it
    [InlineData(500, 4, "BELOW_MINIMUM")]
    public void StraightLimits(decimal maxStraight, decimal risk, string? expectedError)
    {
        var limits = FakeAccountsDirectory.DefaultLimits with { MaxStraight = maxStraight };

        var result = WagerService.ValidateWagerLimits(limits, Straight(risk: risk));

        result.ErrorCode.Should().Be(expectedError);
    }

    [Fact]
    public void Parlay_WithMoreLegsThanAllowed_IsRefused()
    {
        var limits = FakeAccountsDirectory.DefaultLimits with { MaxParlayLegs = 2 };
        var request = new CreateWagerRequest
        {
            CustomerId = 1, WagerType = WagerType.Parlay, RiskAmount = 10m,
            Items = Enumerable.Range(1, 3).Select(i => new WagerItemRequest { GamePeriodId = i }).ToList()
        };

        WagerService.ValidateWagerLimits(limits, request).ErrorCode.Should().Be("LIMIT_EXCEEDED");
    }

    [Fact]
    public void Parlay_WinAboveMaxPayout_IsCapped_ZeroMeansNoCap()
    {
        var capped = FakeAccountsDirectory.DefaultLimits with { MaxParlayPayout = 1000m };

        WagerService.CapParlayWin(capped, WagerType.Parlay, 1500m).Should().Be(1000m, "legacy BetMaker caps the to-win");
        WagerService.CapParlayWin(capped, WagerType.Parlay, 900m).Should().Be(900m);
        WagerService.CapParlayWin(capped, WagerType.Straight, 5000m).Should().Be(5000m);
        WagerService.CapParlayWin(capped with { MaxParlayPayout = 0 }, WagerType.Parlay, 1e9m).Should().Be(1e9m);
        WagerService.CapParlayWin(null, WagerType.Parlay, 1e9m).Should().Be(1e9m);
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

        _directory.AddAgent(1).AddAgent(2, parentAgentId: 1).AddAgent(9)
            .AddCustomer(1, "cust1", agentId: 2)
            .AddCustomer(2, "cust2", agentId: 2, canWager: false)
            .AddCustomer(3, "cust3", agentId: 9);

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

    /// <summary>A token for <paramref name="role"/> with the permissions auth-service gives that role.</summary>
    /// <param name="domainId">The accounts-service customer or agent id (the token's domain_id).</param>
    public void Set(string loginName, CogUserType userType, string role, int? domainId = null) =>
        SetWithPermissions(loginName, userType, role, AuthServiceRolePermissions.For([role]), domainId);

    /// <summary>A token with exactly these permissions (a role an administrator edited or created).</summary>
    public void SetWithPermissions(
        string loginName, CogUserType userType, string role, IEnumerable<string> permissions, int? domainId = null)
    {
        var claims = new List<Claim>
        {
            new(CogClaimTypes.Subject, "1"),
            new(CogClaimTypes.LoginName, loginName),
            new(CogClaimTypes.UserType, ((int)userType).ToString()),
            new(CogClaimTypes.Role, role)
        };
        claims.AddRange(permissions.Select(p => new Claim(CogClaimTypes.Permission, p)));
        if (domainId is { } id) claims.Add(new Claim(CogClaimTypes.DomainId, id.ToString()));
        Current = CogPrincipal.FromClaims(new ClaimsPrincipal(new ClaimsIdentity(claims, "test")));
    }
}
