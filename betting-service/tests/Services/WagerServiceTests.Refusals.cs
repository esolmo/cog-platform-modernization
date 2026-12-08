using BettingService.Data;
using BettingService.Entities;
using BettingService.Models.Requests;
using Cog.ServiceDefaults.Ledger;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace BettingService.Tests.Services;

/// <summary>Placement and grading refusals: what each one leaves behind (nothing held, nothing saved).</summary>
public partial class WagerServiceTests
{
    private sealed class FailingSave(Exception error) : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default) => throw error;
    }

    [Fact]
    public async Task CreateWager_LedgerRejectsTheHold_IsRefused_WithItsReason()
    {
        _ledger.NextHoldOutcome = LedgerOutcome.Rejected;

        var result = await _sut.CreateWagerAsync(Straight(), CancellationToken.None);

        result.ErrorCode.Should().Be("LEDGER_REJECTED");
        result.Error.Should().Be("refused");
        (await _db.Wagers.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task CreateWager_SavingFails_ReleasesTheHold_AndRethrows()
    {
        await using var failing = new BettingDbContext(new DbContextOptionsBuilder<BettingDbContext>(_options)
            .AddInterceptors(new FailingSave(new DbUpdateException("disk full"))).Options);

        var act = () => CreateService(failing).CreateWagerAsync(Straight(key: "k-1"), CancellationToken.None);

        await act.Should().ThrowAsync<DbUpdateException>().WithMessage("disk full");
        var hold = _ledger.Holds.Should().ContainSingle().Subject;
        _ledger.Released.Should().Equal(hold.Reference);
        (await _db.Wagers.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task CreateWager_TheSamePeriodTwice_IsRefused_BeforeAnythingIsHeld()
    {
        var request = Straight();
        request.WagerType = WagerType.Parlay;
        request.Items.Add(new WagerItemRequest { GamePeriodId = 1, ItemType = WagerItemType.Total, Side = WagerSide.Over });

        (await _sut.CreateWagerAsync(request, CancellationToken.None)).ErrorCode.Should().Be("DUPLICATE_LEG");
        _ledger.Holds.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateWager_OnAPeriodThatDoesNotExist_IsRefused()
    {
        (await _sut.CreateWagerAsync(Straight(periodId: 404), CancellationToken.None)).ErrorCode.Should().Be("GAME_NOT_FOUND");
        _ledger.Holds.Should().BeEmpty();
    }

    [Theory]
    [InlineData(GameStatus.InProgress)]
    [InlineData(GameStatus.Postponed)]
    [InlineData(GameStatus.Final)]
    public async Task CreateWager_OnAGameThatIsNotUpcoming_IsOffline(GameStatus status)
    {
        (await _db.Games.SingleAsync(g => g.Id == 1)).Status = status;
        await _db.SaveChangesAsync();

        (await _sut.CreateWagerAsync(Straight(), CancellationToken.None)).ErrorCode.Should().Be("GAME_OFFLINE");
    }

    [Fact]
    public async Task CreateWager_OnAPeriodWithoutLines_IsOffline()
    {
        _db.GamePeriods.Add(new GamePeriod { Id = 5, GameId = 1, PeriodDescription = "1st Half", PeriodNumber = 1 });
        await _db.SaveChangesAsync();

        (await _sut.CreateWagerAsync(Straight(periodId: 5), CancellationToken.None)).ErrorCode.Should().Be("GAME_OFFLINE");
    }

    [Fact]
    public async Task QuoteWager_ForAWagerTypeNotOffered_IsRefused()
    {
        var request = Straight();
        request.WagerType = (WagerType)99;

        (await _sut.QuoteWagerAsync(request, CancellationToken.None)).ErrorCode.Should().Be("NOT_SUPPORTED");
    }

    [Fact]
    public async Task GetWager_ThatDoesNotExist_IsNotFound()
    {
        (await _sut.GetWagerByIdAsync(404, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
    }

    [Fact]
    public async Task GetWagersByCustomer_ForACustomerAccountsDoesNotKnow_IsNotFound_NotAnEmptyList()
    {
        (await _sut.GetWagersByCustomerAsync(404, WagerListFilter.All, 1, 25, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
    }

    [Fact]
    public async Task GradeGame_UnknownGame_IsNotFound()
    {
        (await _sut.GradeGameAsync(404, Scores(Score(1, 1, 0)), CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
    }

    [Theory]
    [InlineData(GameStatus.Final, "ALREADY_GRADED")]
    [InlineData(GameStatus.Cancelled, "INVALID_STATE")]
    public async Task GradeGame_AFinalOrCancelledGame_IsRefused(GameStatus status, string code)
    {
        (await _db.Games.SingleAsync(g => g.Id == 1)).Status = status;
        await _db.SaveChangesAsync();

        (await _sut.GradeGameAsync(1, Scores(Score(1, 21, 14)), CancellationToken.None)).ErrorCode.Should().Be(code);
    }

    [Fact]
    public async Task GradeGame_WithAScoreForAnotherGamesPeriod_IsRefused_AndNamesIt()
    {
        var result = await _sut.GradeGameAsync(1, Scores(Score(1, 21, 14), Score(3, 7, 0)), CancellationToken.None);

        result.ErrorCode.Should().Be("INVALID_PERIOD");
        result.Error.Should().EndWith("3");
        (await _db.Games.AsNoTracking().SingleAsync(g => g.Id == 1)).Status.Should().Be(GameStatus.Upcoming);
    }
}
