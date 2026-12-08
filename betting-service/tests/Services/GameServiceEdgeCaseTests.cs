using BettingService.Data;
using BettingService.Entities;
using BettingService.Models.Requests;
using BettingService.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BettingService.Tests.Services;

/// <summary>Listing filters, missing records, and saves that lose a race.</summary>
public class GameServiceEdgeCaseTests : IDisposable
{
    /// <summary>Fails the next save as if another request had changed the game first.</summary>
    private sealed class ConflictOnce : SaveChangesInterceptor
    {
        public bool Armed { get; set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
        {
            if (!Armed) return ValueTask.FromResult(result);
            Armed = false;
            throw new DbUpdateConcurrencyException("The game was changed by another request.");
        }
    }

    private readonly ConflictOnce _conflict = new();
    private readonly BettingDbContext _db;
    private readonly GameService _sut;
    private static readonly DateTime Now = DateTime.UtcNow;

    public GameServiceEdgeCaseTests()
    {
        _db = new BettingDbContext(new DbContextOptionsBuilder<BettingDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).AddInterceptors(_conflict).Options);
        var mapper = new AutoMapper.MapperConfiguration(
            c => c.AddProfile<BettingService.Mapping.BettingMappingProfile>(), NullLoggerFactory.Instance).CreateMapper();
        _sut = new GameService(_db, mapper, NullLogger<GameService>.Instance);

        _db.SportTypes.AddRange(
            new SportType { Id = 1, Name = "Football", Code = "NFL", IsActive = true, DisplayOrder = 2 },
            new SportType { Id = 2, Name = "Hockey", Code = "NHL", IsActive = false, DisplayOrder = 1 });
        _db.Games.AddRange(
            Game(1, 1, GameStatus.Upcoming, Now.AddDays(1)),
            Game(2, 1, GameStatus.InProgress, Now),
            Game(3, 2, GameStatus.Upcoming, Now.AddDays(5)),
            Game(4, 1, GameStatus.Final, Now.AddDays(-1)),
            Game(5, 1, GameStatus.Postponed, Now.AddDays(2)),
            Game(6, 1, GameStatus.Postponed, Now.AddDays(2)),
            Game(7, 1, GameStatus.Cancelled, Now.AddDays(3)));
        _db.GamePeriods.Add(new GamePeriod { Id = 10, GameId = 1, PeriodDescription = "Full Game", PeriodNumber = 0 });
        _db.SaveChanges();
    }

    public void Dispose() => _db.Dispose();

    private static Game Game(int id, int sport, GameStatus status, DateTime date) =>
        new() { Id = id, SportTypeId = sport, HomeTeam = $"Home{id}", AwayTeam = $"Away{id}", GameDate = date, Status = status };

    private async Task<int[]> ListIds(int? sport = null, DateTime? from = null, DateTime? to = null, GameStatus? status = null,
        int page = 1, int pageSize = 50) =>
        (await _sut.GetGamesAsync(sport, from, to, status, page, pageSize, default)).Items.Select(g => g.Id).ToArray();

    // ── Listing ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task Without_a_status_only_open_games_are_listed_by_date()
    {
        (await ListIds()).Should().Equal(2, 1, 3);
    }

    [Theory]
    [InlineData(GameStatus.Final, new[] { 4 })]
    [InlineData(GameStatus.Postponed, new[] { 5, 6 })]
    [InlineData(GameStatus.Cancelled, new[] { 7 })]
    [InlineData(GameStatus.InProgress, new[] { 2 })]
    public async Task A_status_lists_exactly_the_games_in_it_including_closed_ones(GameStatus status, int[] expected)
    {
        (await ListIds(status: status)).Should().Equal(expected);
    }

    [Fact]
    public async Task The_status_is_filtered_before_paging_so_every_page_is_searched()
    {
        // Two postponed games among seven: one per page, both found, and the total counts only them.
        var first = await _sut.GetGamesAsync(null, null, null, GameStatus.Postponed, 1, 1, default);
        var second = await _sut.GetGamesAsync(null, null, null, GameStatus.Postponed, 2, 1, default);

        first.TotalCount.Should().Be(2);
        first.Items.Select(g => g.Id).Concat(second.Items.Select(g => g.Id)).Should().Equal(5, 6);
    }

    [Fact]
    public async Task Sport_and_date_filters_narrow_the_list()
    {
        (await ListIds(sport: 2)).Should().Equal(3);
        (await ListIds(from: Now.AddDays(0.5))).Should().Equal(1, 3);
        (await ListIds(to: Now.AddDays(0.5))).Should().Equal(2);
        (await ListIds(sport: 1, from: Now.AddDays(-2), to: Now.AddDays(4), status: GameStatus.Postponed)).Should().Equal(5, 6);
    }

    [Fact]
    public async Task All_sport_types_include_inactive_ones_in_display_order()
    {
        (await _sut.GetAllSportTypesAsync(default)).Select(s => s.Id).Should().Equal(2, 1);
        (await _sut.GetActiveSportTypesAsync(default)).Select(s => s.Id).Should().Equal(1);
    }

    // ── Missing records and closed games ───────────────────────────────────────

    [Fact]
    public async Task Changing_a_game_that_does_not_exist_is_not_found()
    {
        (await _sut.UpdateGameStatusAsync(99, new UpdateGameStatusRequest { Status = GameStatus.Final }, default)).ErrorCode.Should().Be("NOT_FOUND");
        (await _sut.DeleteGameAsync(99, default)).ErrorCode.Should().Be("NOT_FOUND");
        (await _sut.AddPeriodAsync(99, new CreateGamePeriodRequest { PeriodDescription = "1H", PeriodNumber = 1 }, default)).ErrorCode.Should().Be("NOT_FOUND");
    }

    [Fact]
    public async Task A_game_in_progress_cannot_be_deleted()
    {
        (await _sut.DeleteGameAsync(2, default)).ErrorCode.Should().Be("INVALID_STATE");
        (await _db.Games.AnyAsync(g => g.Id == 2)).Should().BeTrue();
    }

    [Fact]
    public async Task A_period_with_wagers_cannot_be_removed_and_neither_can_its_game()
    {
        _db.WagerItems.Add(new WagerItem { WagerId = 500, GamePeriodId = 10, LegNumber = 1 });
        await _db.SaveChangesAsync();

        (await _sut.RemovePeriodAsync(1, 10, default)).ErrorCode.Should().Be("HAS_WAGERS");
        (await _sut.DeleteGameAsync(1, default)).ErrorCode.Should().Be("HAS_WAGERS");
        (await _db.GamePeriods.AnyAsync(p => p.Id == 10)).Should().BeTrue();
    }

    [Fact]
    public async Task A_period_is_removed_only_from_its_own_game()
    {
        (await _sut.RemovePeriodAsync(3, 10, default)).ErrorCode.Should().Be("NOT_FOUND");
        (await _db.GamePeriods.AnyAsync(p => p.Id == 10)).Should().BeTrue();
    }

    [Fact]
    public async Task A_sport_type_cannot_take_another_ones_code_in_any_case()
    {
        var result = await _sut.UpdateSportTypeAsync(2, new UpdateSportTypeRequest { Name = "Hockey", Code = "nfl", IsActive = true }, default);

        result.ErrorCode.Should().Be("DUPLICATE_CODE");
        (await _db.SportTypes.AsNoTracking().SingleAsync(s => s.Id == 2)).Code.Should().Be("NHL");
    }

    // ── Lost races ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task An_edit_that_loses_a_race_is_a_conflict_not_a_silent_overwrite()
    {
        _conflict.Armed = true;

        var result = await _sut.UpdateGameAsync(1, new UpdateGameRequest { HomeTeam = "Late", AwayTeam = "Edit", GameDate = Now }, default);

        result.ErrorCode.Should().Be("CONFLICT");
        _db.ChangeTracker.Clear();
        (await _db.Games.SingleAsync(g => g.Id == 1)).HomeTeam.Should().Be("Home1");
    }

    [Fact]
    public async Task A_status_change_that_loses_a_race_is_a_conflict()
    {
        _conflict.Armed = true;

        var result = await _sut.UpdateGameStatusAsync(1, new UpdateGameStatusRequest { Status = GameStatus.InProgress }, default);

        result.ErrorCode.Should().Be("CONFLICT");
    }
}
