using BettingService.Data;
using BettingService.Entities;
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
}
