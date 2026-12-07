using FluentAssertions;
using LotteryService.Data;
using LotteryService.Entities;
using LotteryService.Models;
using LotteryService.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Cog.ServiceDefaults.Ledger;
using Moq;
using Xunit;

namespace LotteryService.Tests.Unit;

public class LotteryServiceTests : IDisposable
{
    private readonly LotteryDbContext _db;
    /// <summary>Fixed clock (10:00 UTC) so drawing-time arithmetic never straddles midnight.</summary>
    private static readonly DateTime Now = new(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc);
    private readonly Mock<IAccountsLedgerClient> _ledger = new();
    private readonly LotteryGameService _service;

    public LotteryServiceTests()
    {
        var options = new DbContextOptionsBuilder<LotteryDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _db = new LotteryDbContext(options);
        _db.Database.EnsureCreated();

        _ledger.Setup(l => l.DebitAsync(It.IsAny<string>(), It.IsAny<LedgerCustomer>(), It.IsAny<decimal>(),
                It.IsAny<LedgerEntryType>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(LedgerResult.Ok);
        _service = new LotteryGameService(_db, _ledger.Object, new FixedClock(Now), NullLogger<LotteryGameService>.Instance);

        SeedTestData();
    }

    [Fact]
    public async Task GetAvailableDrawings_ReturnsOnlyFutureActiveDrawings()
    {
        var drawings = await _service.GetAvailableDrawingsAsync(1);

        drawings.Should().HaveCount(2);
        drawings.Should().AllSatisfy(d => d.DrawingDate.Should().BeAfter(Now));
    }

    [Fact]
    public async Task GetAvailableDrawings_ExcludesPastDrawings()
    {
        var drawings = await _service.GetAvailableDrawingsAsync(1);

        drawings.Should().NotContain(d => d.Name.Contains("Past"));
    }

    [Fact]
    public async Task GetAvailableDrawings_ExcludesDrawingsPastTheirSalesCutoff()
    {
        var drawings = await _service.GetAvailableDrawingsAsync(1);

        drawings.Should().NotContain(d => d.Name == "Imminent Draw");
    }

    [Fact]
    public async Task GetAvailableDrawings_StopsAtTheAdvancePurchaseLimit()
    {
        var lastDay = Now.Date.AddDays(LotteryGameService.MaxAdvancePlayDays);
        _db.DrawingDetails.AddRange(
            new DrawingDetail
            {
                Id = 5, LotteryGameId = 1, Name = "Last Bookable Draw",
                DrawingDate = lastDay.AddHours(23).AddMinutes(59), TimeZoneId = "UTC", MinutesToDraw = 5, IsActive = true
            },
            new DrawingDetail
            {
                Id = 6, LotteryGameId = 1, Name = "Too Far Draw",
                DrawingDate = lastDay.AddDays(1), TimeZoneId = "UTC", MinutesToDraw = 5, IsActive = true
            });
        await _db.SaveChangesAsync();

        var drawings = await _service.GetAvailableDrawingsAsync(1);

        drawings.Should().Contain(d => d.Name == "Last Bookable Draw");
        drawings.Should().NotContain(d => d.Name == "Too Far Draw");
        (await _service.PurchaseTicketAsync(1, 10, new PurchaseRequest(5, lastDay, PickType.Straight,
            [new PickRequest(1, 2, 3, 0, 5m)]))).IsSuccess.Should().BeTrue("every listed drawing can be bought");
    }

    [Fact]
    public async Task PurchaseTicket_WithSufficientBalance_Succeeds()
    {
        var request = new PurchaseRequest(
            DrawingDetailId: 1,
            DateToPlay: Now.Date,
            PickType: PickType.Straight,
            Picks: [new PickRequest(1, 2, 3, 0, 5m)]);

        var result = await _service.PurchaseTicketAsync(1, 10, request);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Total.Should().Be(5m);
        result.Value.EventDate.Should().Be(Now.Date.AddHours(16), "the drawing's own date and time");
        _ledger.Verify(l => l.DebitAsync(It.Is<string>(r => r.StartsWith("lottery:ticket:")), LedgerCustomer.ById(1), 5m,
            It.IsAny<LedgerEntryType>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task PurchaseTicket_WithInsufficientBalance_ReturnsFailure()
    {
        _ledger.Setup(l => l.DebitAsync(It.IsAny<string>(), It.IsAny<LedgerCustomer>(), It.IsAny<decimal>(),
                It.IsAny<LedgerEntryType>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LedgerResult(LedgerOutcome.InsufficientCredit, "INSUFFICIENT_CREDIT", "available 1.00"));

        var request = new PurchaseRequest(
            DrawingDetailId: 1,
            DateToPlay: Now.Date,
            PickType: PickType.Straight,
            Picks: [new PickRequest(1, 2, 3, 0, 50m)]);

        var result = await _service.PurchaseTicketAsync(1, 10, request);

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("INSUFFICIENT_BALANCE");
        _db.LotteryTickets.Should().BeEmpty();
    }

    [Fact]
    public async Task PurchaseTicket_AccountsUnavailable_StoresNothing()
    {
        _ledger.Setup(l => l.DebitAsync(It.IsAny<string>(), It.IsAny<LedgerCustomer>(), It.IsAny<decimal>(),
                It.IsAny<LedgerEntryType>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LedgerResult(LedgerOutcome.Unavailable, "ACCOUNTS_UNAVAILABLE"));

        var result = await _service.PurchaseTicketAsync(1, 10,
            new PurchaseRequest(1, Now.Date, PickType.Straight, [new PickRequest(1, 2, 3, 0, 5m)]));

        result.ErrorCode.Should().Be("ACCOUNTS_UNAVAILABLE");
        _db.LotteryTickets.Should().BeEmpty();
    }

    [Fact]
    public async Task PurchaseTicket_AfterSalesCutoff_IsRefused_AndChargesNothing()
    {
        // Drawing 4 is at 10:03 today with a 5-minute cutoff: sales closed at 09:58.
        var result = await _service.PurchaseTicketAsync(1, 10,
            new PurchaseRequest(4, Now.Date, PickType.Straight, [new PickRequest(1, 2, 3, 0, 5m)]));

        result.ErrorCode.Should().Be("SALES_CLOSED");
        _ledger.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    [InlineData(7)]
    public async Task PurchaseTicket_ForAnotherDayThanTheDrawings_IsRefused_AndChargesNothing(int daysOff)
    {
        // Drawing 1 takes place today; a ticket for any other day would name a different draw.
        var result = await _service.PurchaseTicketAsync(1, 10,
            new PurchaseRequest(1, Now.Date.AddDays(daysOff), PickType.Straight, [new PickRequest(1, 2, 3, 0, 5m)]));

        result.ErrorCode.Should().Be("PLAY_DATE_MISMATCH");
        result.Error.Should().Contain("2026-06-01");
        _ledger.VerifyNoOtherCalls();
        _db.LotteryTickets.Should().BeEmpty();
    }

    [Fact]
    public async Task PurchaseTicket_PlayDateWithATimeOfDay_UsesItsDate()
    {
        var result = await _service.PurchaseTicketAsync(1, 10,
            new PurchaseRequest(1, Now.Date.AddHours(23).AddMinutes(59), PickType.Straight, [new PickRequest(1, 2, 3, 0, 5m)]));

        result.IsSuccess.Should().BeTrue();
        result.Value!.DateToPlay.Should().Be(Now.Date);
    }

    [Fact]
    public async Task PurchaseTicket_PlayDateWithAnOffset_IsComparedInUtc()
    {
        // 2026-06-02T01:00+02:00 is 2026-06-01T23:00Z: drawing 1's day. Deserialising an offset
        // yields a Local DateTime, whatever the server's zone is.
        var withOffset = new DateTimeOffset(2026, 6, 2, 1, 0, 0, TimeSpan.FromHours(2)).LocalDateTime;

        var result = await _service.PurchaseTicketAsync(1, 10,
            new PurchaseRequest(1, withOffset, PickType.Straight, [new PickRequest(1, 2, 3, 0, 5m)]));

        result.IsSuccess.Should().BeTrue();
        result.Value!.DateToPlay.Should().Be(Now.Date);
    }

    [Fact]
    public async Task PurchaseTicket_StoresTheDrawingsDateAndTime()
    {
        var result = await _service.PurchaseTicketAsync(1, 10,
            new PurchaseRequest(2, Now.Date, PickType.Straight, [new PickRequest(1, 2, 3, 0, 5m)]));

        result.Value!.DateToPlay.Should().Be(Now.Date);
        result.Value.EventDate.Should().Be(Now.AddHours(12));
        result.Value.EventDate.Kind.Should().Be(DateTimeKind.Utc);
        _ledger.Verify(l => l.DebitAsync(It.IsAny<string>(), It.IsAny<LedgerCustomer>(), It.IsAny<decimal>(),
            It.IsAny<LedgerEntryType>(), "Lottery Evening Draw 2026-06-01", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task PurchaseTicket_TooFarAhead_IsRefused()
    {
        var farDay = Now.Date.AddDays(LotteryGameService.MaxAdvancePlayDays + 1);
        _db.DrawingDetails.Add(new DrawingDetail
        {
            Id = 5, LotteryGameId = 1, Name = "Far Draw",
            DrawingDate = farDay.AddHours(16), TimeZoneId = "UTC", MinutesToDraw = 5, IsActive = true
        });
        await _db.SaveChangesAsync();

        var result = await _service.PurchaseTicketAsync(1, 10,
            new PurchaseRequest(5, farDay, PickType.Straight, [new PickRequest(1, 2, 3, 0, 5m)]));

        result.ErrorCode.Should().Be("DATE_OUT_OF_RANGE");
        _ledger.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(1000.01, 1)]
    [InlineData(5, 10)]
    [InlineData(5, -1)]
    public async Task PurchaseTicket_InvalidPick_IsRejected(decimal amount, int digit)
    {
        var result = await _service.PurchaseTicketAsync(1, 10,
            new PurchaseRequest(1, Now.Date, PickType.Straight, [new PickRequest(digit, 2, 3, 0, amount)]));

        result.ErrorCode.Should().Be("INVALID_REQUEST");
        _ledger.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task GetTicket_ForAnotherCustomer_ReturnsNull()
    {
        var bought = await _service.PurchaseTicketAsync(1, 10,
            new PurchaseRequest(1, Now.Date, PickType.Straight, [new PickRequest(1, 2, 3, 0, 5m)]));

        (await _service.GetTicketAsync(bought.Value!.Id, ownerCustomerId: 1)).Should().NotBeNull();
        (await _service.GetTicketAsync(bought.Value.Id, ownerCustomerId: 2)).Should().BeNull();
        (await _service.GetTicketAsync(bought.Value.Id, ownerCustomerId: null)).Should().NotBeNull();
    }

    [Fact]
    public async Task PurchaseTicket_WithExpiredDrawing_ReturnsFailure()
    {
        var request = new PurchaseRequest(
            DrawingDetailId: 99, // expired drawing id
            DateToPlay: Now.Date,
            PickType: PickType.Straight,
            Picks: [new PickRequest(1, 2, 3, 0, 5m)]);

        var result = await _service.PurchaseTicketAsync(1, 10, request);

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("DRAWING_NOT_FOUND");
    }

    // ── Game prize multipliers ───────────────────────────────────────────────────

    [Fact]
    public async Task PurchaseAndPreview_PayTheGamesMultiplier_ForTheirPickType()
    {
        var game = await _db.LotteryGames.SingleAsync(g => g.Id == 1);
        game.StraightPrizeMultiplier = 550m;
        game.BoxedPrizeMultiplier = 90m;
        await _db.SaveChangesAsync();

        var straight = await _service.PurchaseTicketAsync(1, 10,
            new PurchaseRequest(1, Now.Date, PickType.Straight, [new PickRequest(1, 2, 3, 0, 2m)]));
        var boxedPreview = await _service.PreviewPicksAsync(
            new PurchaseRequest(1, Now.Date, PickType.Boxed, [new PickRequest(1, 2, 3, 0, 6m)]));

        straight.Value!.Picks.Should().ContainSingle().Which.Prize.Should().Be(1100m);
        boxedPreview.Value!.Should().HaveCount(6).And.AllSatisfy(p => p.Prize.Should().Be(90m));
    }

    [Fact]
    public async Task SoldTicket_KeepsItsPrize_WhenTheMultiplierChangesLater()
    {
        var sold = await _service.PurchaseTicketAsync(1, 10,
            new PurchaseRequest(1, Now.Date, PickType.Straight, [new PickRequest(1, 2, 3, 0, 1m)]));
        var game = await _db.LotteryGames.SingleAsync(g => g.Id == 1);
        game.StraightPrizeMultiplier = 700m;
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        var stored = await _db.LotteryPickEntries.AsNoTracking().SingleAsync(p => p.TicketId == sold.Value!.Id);

        stored.Prize.Should().Be(100m, "the prize is fixed when the ticket is bought");
    }

    [Fact]
    public void ExpandPicks_StraightPick3_ReturnsSingleEntry()
    {
        var request = new PurchaseRequest(
            DrawingDetailId: 1,
            DateToPlay: DateTime.Today,
            PickType: PickType.Straight,
            Picks: [new PickRequest(4, 5, 6, 0, 10m)]);

        var picks = _service.ExpandPicks(request, LotteryGameType.Pick3, 100m);

        picks.Should().HaveCount(1);
        picks[0].Cost.Should().Be(10m);
        picks[0].Prize.Should().Be(1000m);
        picks[0].PlayCount.Should().Be(1);
    }

    [Fact]
    public void ExpandPicks_BoxedPick3_ExpandsToSixPermutations()
    {
        // {1,2,3} boxed → 3! = 6 permutations
        var request = new PurchaseRequest(
            DrawingDetailId: 1,
            DateToPlay: DateTime.Today,
            PickType: PickType.Boxed,
            Picks: [new PickRequest(1, 2, 3, 0, 6m)]);

        var picks = _service.ExpandPicks(request, LotteryGameType.Pick3, 100m);

        picks.Should().HaveCount(6);
        picks.Should().AllSatisfy(p => p.PickType.Should().Be(PickType.Boxed));
        picks.Sum(p => p.Cost).Should().Be(6m); // total cost preserved
    }

    [Fact]
    public void ExpandPicks_BoxedPick4EndingInZero_KeepsAllFourNumbers()
    {
        var request = new PurchaseRequest(1, DateTime.Today, PickType.Boxed, [new PickRequest(1, 2, 3, 0, 24m)]);

        var picks = _service.ExpandPicks(request, LotteryGameType.Pick4, 100m);

        picks.Should().HaveCount(24, "0 is a digit: 1-2-3-0 has 4! orderings");
        picks.Should().Contain(p => p.Number1 == 0 && p.Number4 == 3);
    }

    [Fact]
    public async Task PurchaseTicket_Pick3WithAFourthNumber_IsRefused_AndChargesNothing()
    {
        var request = new PurchaseRequest(1, Now.Date, PickType.Straight, [new PickRequest(1, 2, 3, 4, 1m)]);

        (await _service.PurchaseTicketAsync(1, 10, request)).ErrorCode.Should().Be("INVALID_REQUEST");
        _ledger.Verify(l => l.DebitAsync(It.IsAny<string>(), It.IsAny<LedgerCustomer>(), It.IsAny<decimal>(),
            It.IsAny<LedgerEntryType>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task PurchaseTicket_BoxedAmountThatDoesNotSplitEvenly_DebitsWhatTheCustomerEntered()
    {
        // 1.00 over six permutations is 0.1666...; the unrounded sum has more than 2 decimals,
        // which accounts-service refuses.
        var request = new PurchaseRequest(1, Now.Date, PickType.Boxed, [new PickRequest(1, 2, 3, 0, 1m)]);

        var result = await _service.PurchaseTicketAsync(1, 10, request);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.Total.Should().Be(1.00m);
        _ledger.Verify(l => l.DebitAsync(It.IsAny<string>(), LedgerCustomer.ById(1), 1.00m,
            It.IsAny<LedgerEntryType>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task PreviewPicks_UsesTheDrawingsGame_AndRefusesAnUnknownDrawing()
    {
        var preview = await _service.PreviewPicksAsync(
            new PurchaseRequest(1, Now.Date, PickType.Boxed, [new PickRequest(1, 2, 3, 0, 6m)]));
        preview.Value.Should().HaveCount(6);

        (await _service.PreviewPicksAsync(new PurchaseRequest(999, Now.Date, PickType.Straight, [new PickRequest(1, 2, 3, 0, 1m)])))
            .ErrorCode.Should().Be("DRAWING_NOT_FOUND");
        (await _service.PreviewPicksAsync(new PurchaseRequest(1, Now.Date, PickType.Straight, [new PickRequest(1, 2, 3, 4, 1m)])))
            .ErrorCode.Should().Be("INVALID_REQUEST");
    }

    [Fact]
    public async Task GetTicket_ShowsItsGrading()
    {
        var bought = await _service.PurchaseTicketAsync(1, 10,
            new PurchaseRequest(1, Now.Date, PickType.Straight, [new PickRequest(1, 2, 3, 0, 1m)]));
        bought.Value!.Status.Should().Be(TicketStatus.Pending);

        var drawing = await _db.DrawingDetails.SingleAsync(d => d.Id == 1);
        drawing.WinningNumbers = "123";
        var ticket = await _db.LotteryTickets.SingleAsync(t => t.Id == bought.Value.Id);
        (ticket.Status, ticket.Payout, ticket.GradedAt) = (TicketStatus.Won, 100m, Now);
        await _db.SaveChangesAsync();

        (await _service.GetTicketAsync(ticket.Id, ownerCustomerId: 1)).Should().BeEquivalentTo(new
        {
            Status = TicketStatus.Won, Payout = (decimal?)100m, GradedAt = (DateTime?)Now, WinningNumbers = "123"
        });
    }

    [Fact]
    public void ExpandPicks_BoxedPick4_Expands24Permutations()
    {
        // {1,2,3,4} boxed → 4! = 24 permutations
        var request = new PurchaseRequest(
            DrawingDetailId: 1,
            DateToPlay: DateTime.Today,
            PickType: PickType.Boxed,
            Picks: [new PickRequest(1, 2, 3, 4, 24m)]);

        var picks = _service.ExpandPicks(request, LotteryGameType.Pick4, 100m);

        picks.Should().HaveCount(24);
        picks.Sum(p => p.Cost).Should().BeApproximately(24m, 0.01m);
    }

    [Fact]
    public async Task GetCustomerTickets_ReturnsOnlyCustomerTickets()
    {
        var request = new PurchaseRequest(1, Now.Date, PickType.Straight,
            [new PickRequest(1, 2, 3, 0, 5m)]);
        await _service.PurchaseTicketAsync(1, 10, request);
        await _service.PurchaseTicketAsync(2, 10, request); // different customer

        var customer1Tickets = await _service.GetCustomerTicketsAsync(1, null, null);
        customer1Tickets.Should().ContainSingle();
    }

    private void SeedTestData()
    {
        // LotteryGame Id=1 (Pick3) / Id=2 (Pick4) are already seeded via HasData in
        // LotteryDbContext.OnModelCreating, applied by EnsureCreated() above.
        _db.DrawingDetails.AddRange(
            new DrawingDetail
            {
                Id = 1, LotteryGameId = 1, Name = "Morning Draw",
                DrawingDate = Now.AddHours(6), TimeZoneId = "UTC", MinutesToDraw = 5, IsActive = true
            },
            new DrawingDetail
            {
                Id = 2, LotteryGameId = 1, Name = "Evening Draw",
                DrawingDate = Now.AddHours(12), TimeZoneId = "UTC", MinutesToDraw = 5, IsActive = true
            },
            new DrawingDetail
            {
                Id = 3, LotteryGameId = 1, Name = "Past Draw",
                DrawingDate = Now.AddHours(-2), TimeZoneId = "UTC", MinutesToDraw = 5, IsActive = true
            },
            new DrawingDetail
            {
                Id = 4, LotteryGameId = 1, Name = "Imminent Draw",
                DrawingDate = Now.AddMinutes(3), TimeZoneId = "UTC", MinutesToDraw = 5, IsActive = true
            }
        );
        _db.SaveChanges();
    }

    public void Dispose() => _db.Dispose();

    private sealed class FixedClock(DateTime utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utcNow);
    }
}
