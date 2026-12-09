using BettingService.Data;
using BettingService.Entities;
using BettingService.Models.Responses;
using BettingService.Services;
using Cog.ServiceDefaults.Security;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BettingService.Tests.Services;

/// <summary>
/// Directory: master agent 1 → agents 2 and 3; unrelated agent 9.
/// Players: amy (11) and bob (12) under agent 2, cal (13) under agent 3, zed (19) under agent 9.
/// The week is Monday 7 – Sunday 13 December 2026 in New York (UTC−5).
/// </summary>
public sealed class AgentReportServiceTests : IDisposable
{
    private const string NewYork = "America/New_York";
    private static readonly DateTimeOffset Monday = new(2026, 12, 7, 0, 0, 0, TimeSpan.FromHours(-5));
    private static readonly DateTimeOffset NextMonday = Monday.AddDays(7);

    private readonly BettingDbContext _db;
    private readonly FakeAccountsDirectory _directory = new();
    private readonly TestPrincipalAccessor _principal = new();
    private readonly AgentReportService _sut;
    private int _nextId = 1;

    public AgentReportServiceTests()
    {
        _db = new BettingDbContext(new DbContextOptionsBuilder<BettingDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _directory.AddAgent(1).AddAgent(2, 1).AddAgent(3, 1).AddAgent(9);
        _directory.AddCustomer(11, "amy", 2).AddCustomer(12, "bob", 2).AddCustomer(13, "cal", 3).AddCustomer(19, "zed", 9);
        _sut = new AgentReportService(_db, _principal,
            new BettingAccessService(_directory, NullLogger<BettingAccessService>.Instance), _directory, NullLogger<AgentReportService>.Instance);
        _principal.Set("master1", CogUserType.Agent, CogRoles.MasterAgent, domainId: 1);
    }

    public void Dispose() => _db.Dispose();

    /// <summary>A bet graded at <paramref name="gradedLocal"/> New York time (UTC−5 in December).</summary>
    private void Graded(int customerId, string login, int agentId, WagerStatus status, decimal risk, decimal? payout, DateTime gradedLocal) =>
        _db.Wagers.Add(new Wager
        {
            Id = _nextId++, CustomerId = customerId, CustomerLoginName = login, AgentId = agentId, WagerType = WagerType.Straight,
            Status = status, RiskAmount = risk, WinAmount = risk, ActualPayout = payout, GradedAt = gradedLocal.AddHours(5),
            CreatedAt = gradedLocal.AddHours(2),
        });

    private void Open(int customerId, string login, int agentId, decimal risk) =>
        _db.Wagers.Add(new Wager
        {
            Id = _nextId++, CustomerId = customerId, CustomerLoginName = login, AgentId = agentId, WagerType = WagerType.Straight,
            Status = WagerStatus.Pending, RiskAmount = risk, WinAmount = risk, CreatedAt = new DateTime(2026, 12, 9, 15, 0, 0),
        });

    [Fact]
    public async Task WeeklyFigures_AddsEachPlayersResultsPerLocalDay_AcrossTheAgentsSubtree()
    {
        Graded(11, "amy", 2, WagerStatus.Won, 110m, 210m, new DateTime(2026, 12, 7, 22, 0, 0));    // Mon: +100
        Graded(11, "amy", 2, WagerStatus.Lost, 50m, 0m, new DateTime(2026, 12, 7, 23, 30, 0));    // Mon: −50
        Graded(11, "amy", 2, WagerStatus.Lost, 20m, null, new DateTime(2026, 12, 13, 23, 59, 0)); // Sun: −20 (no payout recorded)
        Graded(12, "bob", 2, WagerStatus.Push, 30m, 30m, new DateTime(2026, 12, 9, 12, 0, 0));    // Wed: 0
        Graded(13, "cal", 3, WagerStatus.Won, 10m, 24m, new DateTime(2026, 12, 8, 1, 0, 0));      // Tue 01:00 local (06:00 UTC): +14
        Graded(19, "zed", 9, WagerStatus.Won, 10m, 20m, new DateTime(2026, 12, 8, 12, 0, 0));     // another hierarchy
        Graded(11, "amy", 2, WagerStatus.Won, 10m, 20m, new DateTime(2026, 12, 6, 23, 0, 0));     // the Sunday before
        Graded(11, "amy", 2, WagerStatus.Won, 10m, 20m, new DateTime(2026, 12, 14, 0, 30, 0));    // the Monday after
        Open(11, "amy", 2, 25m);
        Open(11, "amy", 2, 15m);
        await _db.SaveChangesAsync();

        var result = await _sut.GetWeeklyFiguresAsync(null, Monday, NextMonday, NewYork, default);

        result.IsSuccess.Should().BeTrue(result.Error);
        var report = result.Value!;
        report.Days.Should().Equal(Enumerable.Range(7, 7).Select(day => new DateOnly(2026, 12, day)));
        report.Players.Select(p => (p.LoginName, p.AgentId)).Should().Equal(("amy", 2), ("bob", 2), ("cal", 3));
        var amy = report.Players[0];
        amy.Days.Should().Equal(50m, 0m, 0m, 0m, 0m, 0m, -20m);
        amy.Total.Should().Be(30m);
        amy.SettledCount.Should().Be(3);
        amy.PendingRisk.Should().Be(40m);
        amy.PendingCount.Should().Be(2);
        report.Players[1].Days.Should().OnlyContain(day => day == 0m, "a push comes to nothing");
        report.Players[1].SettledCount.Should().Be(1);
        report.Players[2].Days[1].Should().Be(14m, "01:00 Tuesday in New York is Tuesday, though 06:00 UTC");
        report.DayTotals.Should().Equal(50m, 14m, 0m, 0m, 0m, 0m, -20m);
        report.Total.Should().Be(44m);
        report.PendingRisk.Should().Be(40m);
        report.TimeZone.Should().Be(NewYork);
    }

    [Fact]
    public async Task WeeklyFigures_ForOneAgent_ListThatAgentsPlayers()
    {
        Graded(11, "amy", 2, WagerStatus.Won, 10m, 20m, new DateTime(2026, 12, 8, 12, 0, 0));
        Graded(13, "cal", 3, WagerStatus.Won, 10m, 20m, new DateTime(2026, 12, 8, 12, 0, 0));
        await _db.SaveChangesAsync();

        var result = await _sut.GetWeeklyFiguresAsync(3, Monday, NextMonday, NewYork, default);

        result.Value!.Players.Should().ContainSingle().Which.LoginName.Should().Be("cal");
    }

    [Fact]
    public async Task WeeklyFigures_ForAMasterAgent_IncludeTheAgentsUnderIt()
    {
        _principal.SetAdmin();
        Graded(11, "amy", 2, WagerStatus.Won, 10m, 20m, new DateTime(2026, 12, 8, 12, 0, 0));
        Graded(13, "cal", 3, WagerStatus.Won, 10m, 20m, new DateTime(2026, 12, 8, 12, 0, 0));
        Graded(19, "zed", 9, WagerStatus.Won, 10m, 20m, new DateTime(2026, 12, 8, 12, 0, 0));
        await _db.SaveChangesAsync();

        var result = await _sut.GetWeeklyFiguresAsync(1, Monday, NextMonday, NewYork, default);

        result.Value!.Players.Select(p => p.LoginName).Should().Equal("amy", "cal");
    }

    [Fact]
    public async Task WeeklyFigures_ForAnUnknownAgent_AreNotFound()
    {
        _principal.SetAdmin();

        var result = await _sut.GetWeeklyFiguresAsync(77, Monday, NextMonday, NewYork, default);

        result.ErrorCode.Should().Be("NOT_FOUND");
    }

    [Fact]
    public async Task WeeklyFigures_ForOneAgent_SayWhenItsSubAgentsCannotBeRead()
    {
        _principal.SetAdmin();
        _directory.Available = false;

        var result = await _sut.GetWeeklyFiguresAsync(2, Monday, NextMonday, NewYork, default);

        result.ErrorCode.Should().Be("ACCOUNTS_UNAVAILABLE");
    }

    [Fact]
    public async Task WeeklyFigures_PutEachBetInTheRightDay_InAHalfHourZone()
    {
        // Kolkata is UTC+5:30: 18:29 UTC is 23:59 Monday there, 18:30 UTC is 00:00 Tuesday.
        _db.Wagers.AddRange(
            new Wager { Id = 900, CustomerId = 11, CustomerLoginName = "amy", AgentId = 2, WagerType = WagerType.Straight,
                Status = WagerStatus.Won, RiskAmount = 10m, WinAmount = 10m, ActualPayout = 20m, GradedAt = new DateTime(2026, 12, 7, 18, 29, 0) },
            new Wager { Id = 901, CustomerId = 11, CustomerLoginName = "amy", AgentId = 2, WagerType = WagerType.Straight,
                Status = WagerStatus.Lost, RiskAmount = 5m, WinAmount = 5m, ActualPayout = 0m, GradedAt = new DateTime(2026, 12, 7, 18, 30, 0) });
        await _db.SaveChangesAsync();
        var mondayKolkata = new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.FromHours(5.5));

        var report = (await _sut.GetWeeklyFiguresAsync(null, mondayKolkata, mondayKolkata.AddDays(7), "Asia/Kolkata", default)).Value!;

        report.Players.Single().Days.Take(2).Should().Equal(10m, -5m);
    }

    [Fact]
    public async Task WeeklyFigures_ListsAPlayerWithOnlyOpenBets()
    {
        Open(12, "bob", 2, 60m);
        await _db.SaveChangesAsync();

        var report = (await _sut.GetWeeklyFiguresAsync(null, Monday, NextMonday, NewYork, default)).Value!;

        var bob = report.Players.Should().ContainSingle().Subject;
        bob.Total.Should().Be(0m);
        bob.SettledCount.Should().Be(0);
        bob.PendingRisk.Should().Be(60m);
    }

    [Fact]
    public async Task WeeklyFigures_RefusesAnAgentOutsideTheCallersHierarchy()
    {
        _principal.Set("agent2", CogUserType.Agent, CogRoles.Agent, domainId: 2);

        var result = await _sut.GetWeeklyFiguresAsync(9, Monday, NextMonday, NewYork, default);

        result.ErrorCode.Should().Be("FORBIDDEN");
    }

    [Fact]
    public async Task WeeklyFigures_AreForAgents_NotPlayers()
    {
        _principal.Set("amy", CogUserType.Customer, CogRoles.CustomerWeb, domainId: 11);

        var result = await _sut.GetWeeklyFiguresAsync(null, Monday, NextMonday, NewYork, default);

        result.ErrorCode.Should().Be("FORBIDDEN");
    }

    [Fact]
    public async Task WeeklyFigures_ForAdmin_WithoutAnAgent_CoverEveryPlayer()
    {
        _principal.SetAdmin();
        Graded(19, "zed", 9, WagerStatus.Won, 10m, 20m, new DateTime(2026, 12, 8, 12, 0, 0));
        Graded(11, "amy", 2, WagerStatus.Lost, 10m, 0m, new DateTime(2026, 12, 8, 12, 0, 0));
        await _db.SaveChangesAsync();

        var report = (await _sut.GetWeeklyFiguresAsync(null, Monday, NextMonday, NewYork, default)).Value!;

        report.Players.Select(p => p.LoginName).Should().Equal("amy", "zed");
    }

    [Fact]
    public async Task WeeklyFigures_SayWhenAccountsCannotBeReached()
    {
        _directory.Available = false;

        var result = await _sut.GetWeeklyFiguresAsync(null, Monday, NextMonday, NewYork, default);

        result.ErrorCode.Should().Be("ACCOUNTS_UNAVAILABLE");
    }

    [Theory]
    [InlineData(0, "'to' must be after 'from'.")]
    [InlineData(32, "A report covers at most 31 days.")]
    public async Task WeeklyFigures_RefuseABadPeriod(int days, string message)
    {
        var result = await _sut.GetWeeklyFiguresAsync(null, Monday, Monday.AddDays(days), NewYork, default);

        result.ErrorCode.Should().Be("VALIDATION");
        result.Error.Should().Be(message);
    }

    [Fact]
    public async Task WeeklyFigures_RefuseAnUnknownTimeZone()
    {
        var result = await _sut.GetWeeklyFiguresAsync(null, Monday, NextMonday, "Mars/Olympus", default);

        result.Error.Should().Be("Unknown time zone 'Mars/Olympus'.");
    }

    [Fact]
    public void LocalDays_CountTheDaysOfAWeekWithADaylightSavingChange()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(NewYork);
        // 2026-03-08 springs forward: that Sunday is 23 hours long.
        var from = new DateTimeOffset(2026, 3, 2, 0, 0, 0, TimeSpan.FromHours(-5));
        var to = new DateTimeOffset(2026, 3, 9, 0, 0, 0, TimeSpan.FromHours(-4));

        AgentReportService.LocalDays(from, to, zone).Should().Equal(Enumerable.Range(2, 7).Select(day => new DateOnly(2026, 3, day)));
    }

    // ── Position by game ──

    private const int GameHalfPeriod = 102;

    /// <summary>
    /// NFL game 1 (Sat 12 Dec): full game period 101, first half 102. NBA game 2 (Thu 10 Dec):
    /// full game period 201.
    /// </summary>
    private void SeedBoard()
    {
        _db.SportTypes.AddRange(new SportType { Id = 1, Name = "Football", Code = "NFL" }, new SportType { Id = 2, Name = "Basketball", Code = "NBA" });
        _db.Games.AddRange(
            new Game { Id = 1, SportTypeId = 1, AwayTeam = "Jets", HomeTeam = "Bills", GameDate = new DateTime(2026, 12, 12, 18, 0, 0), RotationNumber = "101" },
            new Game { Id = 2, SportTypeId = 2, AwayTeam = "Heat", HomeTeam = "Knicks", GameDate = new DateTime(2026, 12, 10, 0, 30, 0), RotationNumber = "501" });
        _db.GamePeriods.AddRange(
            new GamePeriod { Id = GameHalfPeriod, GameId = 1, PeriodDescription = "1st Half", PeriodNumber = 1 },
            new GamePeriod { Id = 101, GameId = 1, PeriodDescription = "Game", PeriodNumber = 0 },
            new GamePeriod { Id = 201, GameId = 2, PeriodDescription = "Game", PeriodNumber = 0 });
    }

    private void Bet(int customerId, int agentId, WagerType type, decimal risk, decimal toWin,
        params (int Period, WagerItemType Market, WagerSide Side, WagerItemStatus Status)[] legs) =>
        Bet(customerId, agentId, type, WagerStatus.Pending, risk, toWin, legs);

    private void Bet(int customerId, int agentId, WagerType type, WagerStatus status, decimal risk, decimal toWin,
        params (int Period, WagerItemType Market, WagerSide Side, WagerItemStatus Status)[] legs)
    {
        var wager = new Wager
        {
            Id = _nextId++, CustomerId = customerId, CustomerLoginName = $"p{customerId}", AgentId = agentId, WagerType = type,
            Status = status, RiskAmount = risk, WinAmount = toWin, CreatedAt = new DateTime(2026, 12, 9, 15, 0, 0),
        };
        var leg = 1;
        foreach (var (period, market, side, legStatus) in legs)
            wager.Items.Add(new WagerItem { GamePeriodId = period, LegNumber = leg++, ItemType = market, Side = side, Status = legStatus });
        _db.Wagers.Add(wager);
    }

    private static (int, WagerItemType, WagerSide, WagerItemStatus) Leg(int period, WagerItemType market, WagerSide side,
        WagerItemStatus status = WagerItemStatus.Pending) => (period, market, side, status);

    private void SeedPositions()
    {
        SeedBoard();
        Bet(11, 2, WagerType.Straight, 110m, 100m, Leg(101, WagerItemType.Spread, WagerSide.Home));
        Bet(12, 2, WagerType.Straight, 55m, 50m, Leg(101, WagerItemType.Spread, WagerSide.Away));
        Bet(13, 3, WagerType.Straight, 220m, 200m, Leg(101, WagerItemType.Spread, WagerSide.Home));
        Bet(11, 2, WagerType.Straight, 20m, 18m, Leg(GameHalfPeriod, WagerItemType.Total, WagerSide.Under));
        Bet(11, 2, WagerType.Parlay, 10m, 26m,
            Leg(101, WagerItemType.Spread, WagerSide.Home), Leg(201, WagerItemType.MoneyLine, WagerSide.Away),
            Leg(201, WagerItemType.Total, WagerSide.Over, WagerItemStatus.Won));
        Bet(12, 2, WagerType.Teaser, 20m, 20m, Leg(101, WagerItemType.Total, WagerSide.Over));
        Bet(13, 3, WagerType.Reverse, 30m, 60m, Leg(101, WagerItemType.Total, WagerSide.Over));
        Bet(19, 9, WagerType.Straight, 500m, 500m, Leg(101, WagerItemType.Spread, WagerSide.Home));            // another hierarchy
        Bet(11, 2, WagerType.Straight, WagerStatus.Won, 40m, 40m, Leg(101, WagerItemType.Spread, WagerSide.Away, WagerItemStatus.Won)); // graded
    }

    private static SidePosition SideOf(GamePosition game, int periodId, WagerItemType market, WagerSide side) =>
        game.Periods.Single(p => p.PeriodId == periodId).Markets.Single(m => m.ItemType == market).Sides.Single(s => s.Side == side);

    [Fact]
    public async Task Position_AddsTheOpenBetsPerGamePeriodMarketAndSide()
    {
        SeedPositions();
        await _db.SaveChangesAsync();

        var result = await _sut.GetPositionAsync(null, null, default);

        result.IsSuccess.Should().BeTrue(result.Error);
        var report = result.Value!;
        report.Games.Select(g => g.GameId).Should().Equal(2, 1);   // by start time
        report.OpenBets.Should().Be(7);
        report.TotalRisk.Should().Be(110m + 55m + 220m + 20m + 10m + 20m + 30m);

        var football = report.Games[1];
        football.SportName.Should().Be("Football");
        football.GameDate.Kind.Should().Be(DateTimeKind.Utc);
        football.Periods.Select(p => p.Description).Should().Equal("Game", "1st Half");
        football.Periods[0].Markets.Select(m => m.ItemType).Should().Equal(WagerItemType.Spread, WagerItemType.Total);
        football.Periods[0].Markets[0].Sides.Select(s => s.Side).Should().Equal(WagerSide.Away, WagerSide.Home);
        football.Periods[0].Markets[1].Sides.Select(s => s.Side).Should().Equal(WagerSide.Over, WagerSide.Under);

        SideOf(football, 101, WagerItemType.Spread, WagerSide.Home).Should().Be(
            new SidePosition(WagerSide.Home, 2, 330m, 300m, AgentIfWins: 55m - 300m, ParlayLegs: 1, TeaserLegs: 0, IfBetLegs: 0));
        SideOf(football, 101, WagerItemType.Spread, WagerSide.Away).Should().Be(
            new SidePosition(WagerSide.Away, 1, 55m, 50m, AgentIfWins: 330m - 50m, 0, 0, 0));
        SideOf(football, 101, WagerItemType.Total, WagerSide.Over).Should().Be(
            new SidePosition(WagerSide.Over, 0, 0m, 0m, 0m, ParlayLegs: 0, TeaserLegs: 1, IfBetLegs: 1));
        SideOf(football, 101, WagerItemType.Total, WagerSide.Under).Should().Be(new SidePosition(WagerSide.Under, 0, 0m, 0m, 0m, 0, 0, 0));
        SideOf(football, GameHalfPeriod, WagerItemType.Total, WagerSide.Over).AgentIfWins.Should().Be(20m);
        SideOf(football, GameHalfPeriod, WagerItemType.Total, WagerSide.Under).AgentIfWins.Should().Be(-18m);

        // The parlay's decided leg on the basketball total is not on the board any more.
        var basketball = report.Games[0];
        basketball.Periods.Single().Markets.Select(m => m.ItemType).Should().Equal(WagerItemType.MoneyLine);
        SideOf(basketball, 201, WagerItemType.MoneyLine, WagerSide.Away).ParlayLegs.Should().Be(1);
    }

    [Fact]
    public async Task Position_ForOneSport_CountsOnlyTheBetsWithOpenLegsInIt()
    {
        SeedPositions();
        await _db.SaveChangesAsync();

        var result = await _sut.GetPositionAsync(null, 2, default);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.Games.Select(g => g.GameId).Should().Equal(2);
        result.Value.OpenBets.Should().Be(1);
        result.Value.TotalRisk.Should().Be(10m);
    }

    [Fact]
    public async Task Position_ForASubAgent_CoversOnlyItsPlayers()
    {
        SeedPositions();
        await _db.SaveChangesAsync();

        var result = await _sut.GetPositionAsync(3, null, default);

        result.IsSuccess.Should().BeTrue(result.Error);
        var football = result.Value!.Games.Single();
        SideOf(football, 101, WagerItemType.Spread, WagerSide.Home).Should().Be(new SidePosition(WagerSide.Home, 1, 220m, 200m, -200m, 0, 0, 0));
        SideOf(football, 101, WagerItemType.Spread, WagerSide.Away).AgentIfWins.Should().Be(220m);
        result.Value.OpenBets.Should().Be(2);
    }

    [Fact]
    public async Task Position_WithNoOpenBets_IsEmpty()
    {
        SeedBoard();
        await _db.SaveChangesAsync();

        var result = await _sut.GetPositionAsync(null, null, default);

        result.Value!.Games.Should().BeEmpty();
        result.Value.OpenBets.Should().Be(0);
        result.Value.TotalRisk.Should().Be(0m);
    }

    [Fact]
    public async Task Position_ForStaff_CoversEveryAgent()
    {
        SeedPositions();
        await _db.SaveChangesAsync();
        _principal.SetAdmin();

        var result = await _sut.GetPositionAsync(null, null, default);

        result.Value!.OpenBets.Should().Be(8);
    }

    [Fact]
    public async Task Position_IsNotForPlayers_NorForAnotherAgentsHierarchy()
    {
        _principal.Set("amy", CogUserType.Customer, CogRoles.CustomerWeb, domainId: 11);
        var player = await _sut.GetPositionAsync(null, null, default);
        player.ErrorCode.Should().Be("FORBIDDEN");
        player.Error.Should().Be("The position is for agents.");

        _principal.Set("master1", CogUserType.Agent, CogRoles.MasterAgent, domainId: 1);
        (await _sut.GetPositionAsync(9, null, default)).ErrorCode.Should().Be("FORBIDDEN");
    }

    [Theory]
    [InlineData(WagerItemType.Spread, WagerSide.Away, WagerSide.Home)]
    [InlineData(WagerItemType.MoneyLine, WagerSide.Away, WagerSide.Home)]
    [InlineData(WagerItemType.Total, WagerSide.Over, WagerSide.Under)]
    [InlineData(WagerItemType.TeamTotal, WagerSide.Over, WagerSide.Under)]
    public void SidesOf_ListsBothSidesInBoardOrder(WagerItemType market, WagerSide first, WagerSide second) =>
        AgentReportService.SidesOf(market).Should().Equal(first, second);
}
