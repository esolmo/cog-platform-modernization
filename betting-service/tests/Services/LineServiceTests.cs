using System.Security.Claims;
using BettingService.Data;
using BettingService.Entities;
using BettingService.Models.Requests;
using BettingService.Services;
using Cog.ServiceDefaults.Security;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace BettingService.Tests.Services;

/// <summary>Posting lines and shades: closed games, missing periods, access and accounts outages.</summary>
public class LineServiceTests : IDisposable
{
    private const int OpenPeriod = 10, NoLinesPeriod = 11, FinalPeriod = 20, PostponedPeriod = 30, Agent = 5, SubAgent = 6;

    private readonly BettingDbContext _db = new(new DbContextOptionsBuilder<BettingDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly FakeAccountsDirectory _directory = new();
    private readonly IShadeAccessService _access = Substitute.For<IShadeAccessService>();
    private readonly LineService _sut;

    public LineServiceTests()
    {
        var mapper = new AutoMapper.MapperConfiguration(
            c => c.AddProfile<BettingService.Mapping.BettingMappingProfile>(), NullLoggerFactory.Instance).CreateMapper();
        var principal = Substitute.For<ICurrentPrincipalAccessor>();
        principal.Current.Returns(new ClaimsPrincipal(new ClaimsIdentity([new Claim(CogClaimTypes.LoginName, "lm")], "Bearer")).ToCogPrincipal());
        _sut = new LineService(_db, mapper, _directory, _access, principal, NullLogger<LineService>.Instance);
        _access.CanShadeAsync(default, default).ReturnsForAnyArgs(ShadeAccess.Allowed);
        _access.CanSeeAgentLinesAsync(default, default).ReturnsForAnyArgs(ShadeAccess.Allowed);
        _directory.AddAgent(Agent).AddAgent(SubAgent, parentAgentId: Agent);

        _db.SportTypes.Add(new SportType { Id = 1, Name = "Football", Code = "NFL" });
        _db.Games.AddRange(
            new Game { Id = 1, SportTypeId = 1, HomeTeam = "H", AwayTeam = "A", Status = GameStatus.Upcoming },
            new Game { Id = 2, SportTypeId = 1, HomeTeam = "H", AwayTeam = "A", Status = GameStatus.Final },
            new Game { Id = 3, SportTypeId = 1, HomeTeam = "H", AwayTeam = "A", Status = GameStatus.Postponed });
        _db.GamePeriods.AddRange(
            new GamePeriod { Id = OpenPeriod, GameId = 1, PeriodDescription = "Game" },
            new GamePeriod { Id = NoLinesPeriod, GameId = 1, PeriodDescription = "1st Half", PeriodNumber = 1 },
            new GamePeriod { Id = FinalPeriod, GameId = 2, PeriodDescription = "Game" },
            new GamePeriod { Id = PostponedPeriod, GameId = 3, PeriodDescription = "Game" });
        _db.LineSets.AddRange(
            new LineSet { Id = 100, GamePeriodId = OpenPeriod, Spread = -3, SpreadJuice = -110, OfferingSpread = true, Total = 44, OverJuice = -110, UnderJuice = -110, OfferingTotal = true },
            new LineSet { Id = 200, GamePeriodId = FinalPeriod, Total = 41, OfferingTotal = true });
        _db.SaveChanges();
    }

    public void Dispose() => _db.Dispose();

    // ── Posting lines ──────────────────────────────────────────────────────────

    [Fact]
    public async Task A_total_on_a_period_without_lines_creates_its_line_set()
    {
        var result = await _sut.SetTotalAsync(NoLinesPeriod, new SetTotalRequest { Total = 21.5m, OverJuice = -115, UnderJuice = -105 }, default);

        result.IsSuccess.Should().BeTrue();
        var lines = await _db.LineSets.AsNoTracking().SingleAsync(l => l.GamePeriodId == NoLinesPeriod);
        (lines.Total, lines.OverJuice, lines.UnderJuice, lines.OfferingTotal).Should().Be((21.5m, -115m, -105m, true));
        lines.OfferingSpread.Should().BeFalse();
    }

    [Fact]
    public async Task Money_lines_replace_the_old_ones_and_are_offered()
    {
        (await _sut.SetMoneyLineAsync(OpenPeriod, new SetMoneyLineRequest { HomeMoneyLine = -140, AwayMoneyLine = 120 }, default))
            .Value!.HomeMoneyLine.Should().Be(-140);
        (await _db.LineSets.AsNoTracking().SingleAsync(l => l.Id == 100)).OfferingMoneyLine.Should().BeTrue();
    }

    [Theory]
    [InlineData(FinalPeriod, "INVALID_STATE")]
    [InlineData(PostponedPeriod, "INVALID_STATE")]
    [InlineData(999, "NOT_FOUND")]
    public async Task Lines_on_a_closed_game_or_a_missing_period_are_refused_and_unchanged(int period, string code)
    {
        (await _sut.SetTotalAsync(period, new SetTotalRequest { Total = 50 }, default)).ErrorCode.Should().Be(code);
        (await _sut.SetSpreadAsync(period, new SetSpreadRequest { Spread = 1 }, default)).ErrorCode.Should().Be(code);
        (await _sut.SetMoneyLineAsync(period, new SetMoneyLineRequest { HomeMoneyLine = 100, AwayMoneyLine = -120 }, default)).ErrorCode.Should().Be(code);

        // No line set was created for the refused period, and none was changed.
        var lineSets = await _db.LineSets.AsNoTracking().ToListAsync();
        lineSets.Select(l => l.Id).Should().BeEquivalentTo([100, 200]);
        lineSets.Select(l => l.Total).Should().NotContain(50m);
    }

    // ── Reading lines for an agent ─────────────────────────────────────────────

    [Fact]
    public async Task Lines_for_a_sub_agent_carry_its_parents_shade_when_it_has_none()
    {
        _db.LineShades.Add(new LineShade { LineSetId = 100, AgentId = Agent, SpreadAdjustment = 0.5m });
        await _db.SaveChangesAsync();

        var posted = await _sut.GetLinesByGamePeriodAsync(OpenPeriod, null, default);
        var offered = await _sut.GetLinesByGamePeriodAsync(OpenPeriod, SubAgent, default);

        posted.Value!.Spread.Should().Be(-3);
        offered.Value!.Spread.Should().Be(-2.5m);
    }

    [Fact]
    public async Task Reading_lines_says_why_it_cannot()
    {
        (await _sut.GetLinesByGamePeriodAsync(NoLinesPeriod, null, default)).ErrorCode.Should().Be("NOT_FOUND");

        _access.CanSeeAgentLinesAsync(7, default).Returns(ShadeAccess.Forbidden);
        (await _sut.GetLinesByGamePeriodAsync(OpenPeriod, 7, default)).ErrorCode.Should().Be("FORBIDDEN");

        _access.CanSeeAgentLinesAsync(8, default).Returns(ShadeAccess.Unavailable);
        (await _sut.GetLinesByGamePeriodAsync(OpenPeriod, 8, default)).ErrorCode.Should().Be("ACCOUNTS_UNAVAILABLE");

        _directory.AncestryAvailable = false;
        (await _sut.GetLinesByGamePeriodAsync(OpenPeriod, Agent, default)).ErrorCode.Should().Be("ACCOUNTS_UNAVAILABLE");
    }

    // ── Shades ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_shade_is_created_then_replaced_not_duplicated()
    {
        (await _sut.ApplyShadeAsync(OpenPeriod, new ApplyShadeRequest { AgentId = Agent, SpreadAdjustment = 0.5m }, default)).IsSuccess.Should().BeTrue();
        (await _sut.ApplyShadeAsync(OpenPeriod, new ApplyShadeRequest { AgentId = Agent, TotalAdjustment = -1 }, default)).IsSuccess.Should().BeTrue();

        var shade = await _db.LineShades.AsNoTracking().SingleAsync(s => s.AgentId == Agent);
        (shade.SpreadAdjustment, shade.TotalAdjustment).Should().Be(((decimal?)null, (decimal?)-1m));
        (await _sut.GetShadeAsync(OpenPeriod, Agent, default)).Value!.TotalAdjustment.Should().Be(-1);
    }

    [Fact]
    public async Task Applying_a_shade_says_why_it_cannot()
    {
        var shade = new ApplyShadeRequest { AgentId = Agent, SpreadAdjustment = 0.5m };

        (await _sut.ApplyShadeAsync(NoLinesPeriod, shade, default)).ErrorCode.Should().Be("NOT_FOUND");
        (await _sut.ApplyShadeAsync(FinalPeriod, shade, default)).ErrorCode.Should().Be("INVALID_STATE");
        (await _sut.ApplyShadeAsync(OpenPeriod, new ApplyShadeRequest { AgentId = 404 }, default)).ErrorCode.Should().Be("AGENT_NOT_FOUND");

        _access.CanShadeAsync(9, default).Returns(ShadeAccess.Forbidden);
        (await _sut.ApplyShadeAsync(OpenPeriod, new ApplyShadeRequest { AgentId = 9 }, default)).ErrorCode.Should().Be("FORBIDDEN");

        _directory.Available = false;
        (await _sut.ApplyShadeAsync(OpenPeriod, shade, default)).ErrorCode.Should().Be("ACCOUNTS_UNAVAILABLE");

        (await _db.LineShades.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Reading_and_removing_shades_respect_access_and_existence()
    {
        _db.LineShades.Add(new LineShade { LineSetId = 100, AgentId = Agent, SpreadAdjustment = 0.5m });
        await _db.SaveChangesAsync();
        _access.CanShadeAsync(9, default).Returns(ShadeAccess.Forbidden);

        (await _sut.GetShadeAsync(OpenPeriod, 9, default)).ErrorCode.Should().Be("FORBIDDEN");
        (await _sut.GetShadeAsync(OpenPeriod, SubAgent, default)).ErrorCode.Should().Be("NOT_FOUND");
        (await _sut.RemoveShadeAsync(OpenPeriod, 9, default)).ErrorCode.Should().Be("FORBIDDEN");
        (await _sut.RemoveShadeAsync(OpenPeriod, SubAgent, default)).ErrorCode.Should().Be("NOT_FOUND");

        (await _sut.RemoveShadeAsync(OpenPeriod, Agent, default)).IsSuccess.Should().BeTrue();
        (await _db.LineShades.CountAsync()).Should().Be(0);
    }
}
