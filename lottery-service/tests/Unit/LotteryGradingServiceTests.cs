using Cog.ServiceDefaults.Ledger;
using FluentAssertions;
using LotteryService.Data;
using LotteryService.Entities;
using LotteryService.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace LotteryService.Tests.Unit;

public class LotteryGradingServiceTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc);
    private const long Pick3Drawing = 1, Pick4Drawing = 2, FutureDrawing = 3;

    private readonly LotteryDbContext _db;
    private readonly Mock<IAccountsLedgerClient> _ledger = new();
    private readonly List<(string Reference, int CustomerId, decimal Amount)> _credits = [];
    private readonly List<(string Reference, int CustomerId, decimal Amount)> _debits = [];
    private readonly LotteryGradingService _sut;

    public LotteryGradingServiceTests()
    {
        _db = new LotteryDbContext(new DbContextOptionsBuilder<LotteryDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _db.Database.EnsureCreated();   // seeds Pick 3 (game 1) and Pick 4 (game 2)

        _ledger.Setup(l => l.CreditAsync(It.IsAny<string>(), It.IsAny<LedgerCustomer>(), It.IsAny<decimal>(),
                It.IsAny<LedgerEntryType>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback((string reference, LedgerCustomer customer, decimal amount, LedgerEntryType _, string? _, CancellationToken _) =>
                _credits.Add((reference, customer.Id!.Value, amount)))
            .ReturnsAsync(LedgerResult.Ok);
        AcceptDebits();

        _sut = new LotteryGradingService(_db, _ledger.Object, new FixedClock(Now), NullLogger<LotteryGradingService>.Instance);

        _db.DrawingDetails.AddRange(
            new DrawingDetail { Id = Pick3Drawing, LotteryGameId = 1, Name = "Midday", DrawingDate = Now.AddHours(-1) },
            new DrawingDetail { Id = Pick4Drawing, LotteryGameId = 2, Name = "Evening", DrawingDate = Now.AddHours(-1) },
            new DrawingDetail { Id = FutureDrawing, LotteryGameId = 1, Name = "Night", DrawingDate = Now.AddHours(2) });
        _db.SaveChanges();
    }

    [Fact]
    public async Task PostResult_PaysWinningPicks_AndMarksEveryTicket()
    {
        var straightWinner = AddTicket(Pick3Drawing, customerId: 7, Pick(1, 2, 3, prize: 100m), Pick(4, 5, 6, prize: 50m));
        var loser = AddTicket(Pick3Drawing, customerId: 8, Pick(3, 2, 1, prize: 100m));
        // A $1 box on 1-2-3 was stored as six straight permutations at 16.67 each.
        var boxWinner = AddTicket(Pick3Drawing, customerId: 9,
            [.. new[] { "123", "132", "213", "231", "312", "321" }.Select(n => Pick(n[0] - '0', n[1] - '0', n[2] - '0', prize: 16.67m, PickType.Boxed))]);

        var result = await _sut.PostResultAsync(Pick3Drawing, "123", "manager1", default);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value.Should().BeEquivalentTo(new { TicketsGraded = 3, Winners = 2, TotalPaid = 116.67m, TicketsAwaitingPayout = 0 });
        _credits.Should().BeEquivalentTo(new[]
        {
            (LotteryGradingService.PayoutReference(straightWinner), 7, 100m),
            (LotteryGradingService.PayoutReference(boxWinner), 9, 16.67m)
        });

        var tickets = await _db.LotteryTickets.AsNoTracking().ToDictionaryAsync(t => t.Id);
        tickets[straightWinner].Should().BeEquivalentTo(new { Status = TicketStatus.Won, Payout = 100m, GradedAt = (DateTime?)Now });
        tickets[loser].Should().BeEquivalentTo(new { Status = TicketStatus.Lost, Payout = 0m, GradedAt = (DateTime?)Now });
        tickets[boxWinner].Status.Should().Be(TicketStatus.Won);

        var drawing = await _db.DrawingDetails.AsNoTracking().SingleAsync(d => d.Id == Pick3Drawing);
        drawing.Should().BeEquivalentTo(new { WinningNumbers = "123", ResultPostedAt = (DateTime?)Now, ResultPostedBy = "manager1" });
    }

    [Fact]
    public async Task PostResult_Pick4_MatchesAllFourDigits_IncludingAZero()
    {
        var winner = AddTicket(Pick4Drawing, customerId: 7, Pick(1, 2, 3, 0, prize: 100m));
        var threeOfFour = AddTicket(Pick4Drawing, customerId: 8, Pick(1, 2, 3, 4, prize: 100m));

        (await _sut.PostResultAsync(Pick4Drawing, "1230", "manager1", default)).Value!.Winners.Should().Be(1);

        _credits.Should().ContainSingle().Which.Reference.Should().Be(LotteryGradingService.PayoutReference(winner));
        (await _db.LotteryTickets.AsNoTracking().SingleAsync(t => t.Id == threeOfFour)).Status.Should().Be(TicketStatus.Lost);
    }

    [Fact]
    public async Task PostResult_SameResultAgain_GradesOnlyWhatIsStillPending()
    {
        AddTicket(Pick3Drawing, customerId: 7, Pick(1, 2, 3, prize: 100m));
        await _sut.PostResultAsync(Pick3Drawing, "123", "manager1", default);

        var again = await _sut.PostResultAsync(Pick3Drawing, "123", "manager2", default);

        again.Value.Should().BeEquivalentTo(new { TicketsGraded = 0, Winners = 0, TotalPaid = 0m });
        _credits.Should().ContainSingle();
        (await _db.DrawingDetails.AsNoTracking().SingleAsync(d => d.Id == Pick3Drawing)).ResultPostedBy.Should().Be("manager1");
    }

    [Fact]
    public async Task PostResult_ADifferentResult_IsRefused_AndChangesNothing()
    {
        AddTicket(Pick3Drawing, customerId: 7, Pick(1, 2, 3, prize: 100m));
        await _sut.PostResultAsync(Pick3Drawing, "123", "manager1", default);

        var changed = await _sut.PostResultAsync(Pick3Drawing, "999", "manager2", default);

        changed.ErrorCode.Should().Be("RESULT_ALREADY_POSTED");
        (await _db.DrawingDetails.AsNoTracking().SingleAsync(d => d.Id == Pick3Drawing)).WinningNumbers.Should().Be("123");
        _credits.Should().ContainSingle();
    }

    [Fact]
    public async Task PostResult_WhenAnotherResultIsSavedFirst_IsRefused_AndPaysNothing()
    {
        // Two managers post at once: the other one's "999" reaches the database just before ours.
        var databaseName = Guid.NewGuid().ToString();
        DbContextOptions<LotteryDbContext> Options(params Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor[] interceptors) =>
            new DbContextOptionsBuilder<LotteryDbContext>().UseInMemoryDatabase(databaseName).AddInterceptors(interceptors).Options;
        await using (var seed = new LotteryDbContext(Options()))
        {
            seed.Database.EnsureCreated();
            seed.DrawingDetails.Add(new DrawingDetail { Id = 50, LotteryGameId = 1, Name = "Race", DrawingDate = Now.AddHours(-1) });
            seed.LotteryTickets.Add(new LotteryTicket
            {
                DrawingDetailId = 50, CustomerId = 7, Description = "t", Picks = [Pick(1, 2, 3, prize: 100m)]
            });
            await seed.SaveChangesAsync();
        }

        await using var db = new LotteryDbContext(Options(new RivalResultInterceptor(() => new LotteryDbContext(Options()), 50, "999")));
        var sut = new LotteryGradingService(db, _ledger.Object, new FixedClock(Now), NullLogger<LotteryGradingService>.Instance);

        var result = await sut.PostResultAsync(50, "123", "manager1", default);

        result.ErrorCode.Should().Be("RESULT_ALREADY_POSTED");
        result.Error.Should().Contain("999");
        _credits.Should().BeEmpty();
    }

    [Theory]
    [InlineData(Pick3Drawing, "1234")]
    [InlineData(Pick3Drawing, "12")]
    [InlineData(Pick3Drawing, "12a")]
    [InlineData(Pick3Drawing, "1 2")]
    [InlineData(Pick3Drawing, "١٢٣")]   // non-ASCII digits
    [InlineData(Pick3Drawing, null)]
    [InlineData(Pick4Drawing, "123")]
    public async Task PostResult_NotTheGamesDigits_IsRefused(long drawingId, string? numbers)
    {
        (await _sut.PostResultAsync(drawingId, numbers, "manager1", default)).ErrorCode.Should().Be("INVALID_REQUEST");
        (await _db.DrawingDetails.AsNoTracking().SingleAsync(d => d.Id == drawingId)).WinningNumbers.Should().BeNull();
    }

    [Fact]
    public async Task PostResult_BeforeTheDraw_IsRefused()
    {
        (await _sut.PostResultAsync(FutureDrawing, "123", "manager1", default)).ErrorCode.Should().Be("DRAWING_NOT_HELD");
    }

    [Fact]
    public async Task PostResult_UnknownDrawing_IsNotFound()
    {
        (await _sut.PostResultAsync(999, "123", "manager1", default)).ErrorCode.Should().Be("NOT_FOUND");
        (await _sut.GradeDrawingAsync(999, default)).ErrorCode.Should().Be("NOT_FOUND");
    }

    [Fact]
    public async Task Grade_WithoutAResult_IsRefused()
    {
        (await _sut.GradeDrawingAsync(Pick3Drawing, default)).ErrorCode.Should().Be("RESULT_NOT_POSTED");
    }

    [Fact]
    public async Task Grade_WhenThePayoutIsNotAccepted_LeavesTheWinnerPending_AndARetryPaysItOnce()
    {
        var winner = AddTicket(Pick3Drawing, customerId: 7, Pick(1, 2, 3, prize: 100m));
        var loser = AddTicket(Pick3Drawing, customerId: 8, Pick(9, 9, 9, prize: 100m));
        _ledger.Setup(l => l.CreditAsync(It.IsAny<string>(), It.IsAny<LedgerCustomer>(), It.IsAny<decimal>(),
                It.IsAny<LedgerEntryType>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LedgerResult(LedgerOutcome.Unavailable, null, "accounts-service is down"));

        var first = await _sut.PostResultAsync(Pick3Drawing, "123", "manager1", default);

        first.Value.Should().BeEquivalentTo(new { TicketsGraded = 1, Winners = 0, TotalPaid = 0m, TicketsAwaitingPayout = 1 });
        (await _db.LotteryTickets.AsNoTracking().SingleAsync(t => t.Id == winner)).Should()
            .BeEquivalentTo(new { Status = TicketStatus.Pending, Payout = (decimal?)null });
        (await _db.LotteryTickets.AsNoTracking().SingleAsync(t => t.Id == loser)).Status.Should().Be(TicketStatus.Lost);

        _ledger.Setup(l => l.CreditAsync(It.IsAny<string>(), It.IsAny<LedgerCustomer>(), It.IsAny<decimal>(),
                It.IsAny<LedgerEntryType>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(LedgerResult.Ok);
        var retry = await _sut.GradeDrawingAsync(Pick3Drawing, default);

        retry.Value.Should().BeEquivalentTo(new { TicketsGraded = 1, Winners = 1, TotalPaid = 100m, TicketsAwaitingPayout = 0 });
        (await _db.LotteryTickets.AsNoTracking().SingleAsync(t => t.Id == winner)).Status.Should().Be(TicketStatus.Won);
        _ledger.Verify(l => l.CreditAsync(LotteryGradingService.PayoutReference(winner), It.IsAny<LedgerCustomer>(), 100m,
            LedgerEntryType.WagerSettlement, It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task Grade_MoreTicketsThanOneBatch_GradesThemAll()
    {
        for (var i = 0; i < LotteryGradingService.GradingBatchSize + 3; i++)
            AddTicket(Pick3Drawing, customerId: 7, Pick(i % 10, 0, 0, prize: 1m));

        var result = await _sut.PostResultAsync(Pick3Drawing, "000", "manager1", default);

        result.Value!.TicketsGraded.Should().Be(LotteryGradingService.GradingBatchSize + 3);
        (await _db.LotteryTickets.CountAsync(t => t.Status == TicketStatus.Pending)).Should().Be(0);
        result.Value.Winners.Should().Be(_credits.Count).And.Be((LotteryGradingService.GradingBatchSize + 3 + 9) / 10);
    }

    [Fact]
    public async Task Grade_OnlyGradesTheDrawingsOwnTickets()
    {
        AddTicket(Pick3Drawing, customerId: 7, Pick(1, 2, 3, prize: 100m));
        var other = AddTicket(FutureDrawing, customerId: 7, Pick(1, 2, 3, prize: 100m));

        await _sut.PostResultAsync(Pick3Drawing, "123", "manager1", default);

        (await _db.LotteryTickets.AsNoTracking().SingleAsync(t => t.Id == other)).Status.Should().Be(TicketStatus.Pending);
    }

    [Fact]
    public async Task GetRecentDrawings_ListsHeldDrawings_NewestFirst_WithPendingCounts()
    {
        _db.DrawingDetails.Add(new DrawingDetail { Id = 4, LotteryGameId = 1, Name = "Old", DrawingDate = Now.AddDays(-10) });
        await _db.SaveChangesAsync();
        AddTicket(Pick3Drawing, customerId: 7, Pick(1, 2, 3, prize: 100m));
        AddTicket(Pick3Drawing, customerId: 8, Pick(9, 9, 9, prize: 100m));
        AddTicket(Pick4Drawing, customerId: 7, Pick(1, 2, 3, 4, prize: 100m));
        await _sut.PostResultAsync(Pick4Drawing, "1234", "manager1", default);

        var recent = await _sut.GetRecentDrawingsAsync(7, default);

        recent.Select(d => d.Id).Should().BeEquivalentTo([Pick3Drawing, Pick4Drawing], "the future and the 10-day-old drawings are left out");
        recent.Single(d => d.Id == Pick3Drawing).Should().BeEquivalentTo(new { WinningNumbers = (string?)null, TicketCount = 2, PendingTicketCount = 2 });
        recent.Single(d => d.Id == Pick4Drawing).Should().BeEquivalentTo(new
        {
            GameType = LotteryGameType.Pick4, WinningNumbers = "1234", ResultPostedBy = "manager1", TicketCount = 1, PendingTicketCount = 0
        });

        (await _sut.GetRecentDrawingsAsync(31, default)).Should().HaveCount(3);
        (await _sut.GetRecentDrawingsAsync(int.MaxValue, default)).Should().HaveCount(3, "the look-back is capped at 31 days");
    }

    // ── Corrections ────────────────────────────────────────────────────────────

    [Fact]
    public async Task Correct_TakesBackAWrongWin_AndPaysTheRealWinner()
    {
        var wronglyPaid = AddTicket(Pick3Drawing, customerId: 7, Pick(1, 2, 3, prize: 100m));
        var realWinner = AddTicket(Pick3Drawing, customerId: 8, Pick(4, 5, 6, prize: 50m));
        var loser = AddTicket(Pick3Drawing, customerId: 9, Pick(9, 9, 9, prize: 70m));
        await _sut.PostResultAsync(Pick3Drawing, "123", "manager1", default);

        var corrected = await _sut.CorrectResultAsync(Pick3Drawing, "456", "  typo: drawn 4-5-6  ", "admin", default);

        corrected.IsSuccess.Should().BeTrue(corrected.Error);
        corrected.Value.Should().BeEquivalentTo(new
        {
            WinningNumbers = "456", ResultVersion = 2, TicketsGraded = 0, TicketsRegraded = 2, NetAdjustment = -50m, TicketsAwaitingAdjustment = 0
        });
        _debits.Should().Equal((LotteryGradingService.CorrectionReference(wronglyPaid, 2), 7, 100m));
        _credits.Should().Contain((LotteryGradingService.CorrectionReference(realWinner, 2), 8, 50m));

        var tickets = await _db.LotteryTickets.AsNoTracking().ToDictionaryAsync(t => t.Id);
        tickets[wronglyPaid].Should().BeEquivalentTo(new { Status = TicketStatus.Lost, Payout = 0m, GradedVersion = 2 });
        tickets[realWinner].Should().BeEquivalentTo(new { Status = TicketStatus.Won, Payout = 50m, GradedVersion = 2 });
        tickets[loser].Should().BeEquivalentTo(new { Status = TicketStatus.Lost, Payout = 0m, GradedVersion = 2 });

        var drawing = (await _sut.GetRecentDrawingsAsync(1, default)).Single(d => d.Id == Pick3Drawing);
        drawing.Should().BeEquivalentTo(new { WinningNumbers = "456", ResultVersion = 2, PendingTicketCount = 0, ResultPostedBy = "manager1" });
        drawing.Corrections.Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            ResultVersion = 2, PreviousNumbers = "123", NewNumbers = "456", Reason = "typo: drawn 4-5-6", CorrectedBy = "admin", CorrectedAt = Now
        });
    }

    [Fact]
    public async Task Correct_Twice_UsesANewReferencePerVersion_AndRunsAgainSafely()
    {
        var ticket = AddTicket(Pick3Drawing, customerId: 7, Pick(1, 2, 3, prize: 100m));
        await _sut.PostResultAsync(Pick3Drawing, "123", "manager1", default);
        await _sut.CorrectResultAsync(Pick3Drawing, "456", "wrong draw", "admin", default);
        await _sut.CorrectResultAsync(Pick3Drawing, "123", "the first was right", "admin", default);

        _debits.Should().Equal((LotteryGradingService.CorrectionReference(ticket, 2), 7, 100m));
        _credits.Select(c => c.Reference).Should().Equal(
            LotteryGradingService.PayoutReference(ticket), LotteryGradingService.CorrectionReference(ticket, 3));
        (await _db.LotteryTickets.AsNoTracking().SingleAsync(t => t.Id == ticket)).Should()
            .BeEquivalentTo(new { Status = TicketStatus.Won, Payout = 100m, GradedVersion = 3 });

        (await _sut.GradeDrawingAsync(Pick3Drawing, default)).Value!.TicketsRegraded.Should().Be(0);
        _credits.Should().HaveCount(2);
    }

    [Fact]
    public async Task Correct_WhenTakingWinningsBackIsRefused_TheTicketKeepsItsWin_UntilGradedAgain()
    {
        var ticket = AddTicket(Pick3Drawing, customerId: 7, Pick(1, 2, 3, prize: 100m));
        await _sut.PostResultAsync(Pick3Drawing, "123", "manager1", default);
        _ledger.Setup(l => l.DebitAsync(It.IsAny<string>(), It.IsAny<LedgerCustomer>(), It.IsAny<decimal>(),
                It.IsAny<LedgerEntryType>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LedgerResult(LedgerOutcome.InsufficientCredit, "INSUFFICIENT_CREDIT", "available 20.00"));

        var corrected = await _sut.CorrectResultAsync(Pick3Drawing, "999", "wrong draw", "admin", default);

        corrected.Value.Should().BeEquivalentTo(new { TicketsRegraded = 0, TicketsAwaitingAdjustment = 1, NetAdjustment = 0m });
        (await _db.LotteryTickets.AsNoTracking().SingleAsync(t => t.Id == ticket)).Should()
            .BeEquivalentTo(new { Status = TicketStatus.Won, Payout = 100m, GradedVersion = 1 });
        (await _sut.GetRecentDrawingsAsync(1, default)).Single(d => d.Id == Pick3Drawing).PendingTicketCount.Should().Be(1);

        AcceptDebits();
        var retry = await _sut.GradeDrawingAsync(Pick3Drawing, default);

        retry.Value.Should().BeEquivalentTo(new { TicketsRegraded = 1, NetAdjustment = -100m, TicketsAwaitingAdjustment = 0 });
        (await _db.LotteryTickets.AsNoTracking().SingleAsync(t => t.Id == ticket)).Should()
            .BeEquivalentTo(new { Status = TicketStatus.Lost, Payout = 0m, GradedVersion = 2 });
    }

    [Fact]
    public async Task Correct_GradesATicketThatWasStillPending_AgainstTheNewResult()
    {
        var ticket = AddTicket(Pick3Drawing, customerId: 7, Pick(4, 5, 6, prize: 100m));
        _db.DrawingDetails.Single(d => d.Id == Pick3Drawing).WinningNumbers = "123";
        _db.DrawingDetails.Single(d => d.Id == Pick3Drawing).ResultVersion = 1;
        await _db.SaveChangesAsync();   // posted, but its tickets were never graded

        var corrected = await _sut.CorrectResultAsync(Pick3Drawing, "456", "wrong draw", "admin", default);

        corrected.Value.Should().BeEquivalentTo(new { TicketsGraded = 1, Winners = 1, TotalPaid = 100m });
        _credits.Should().Equal((LotteryGradingService.PayoutReference(ticket), 7, 100m));
    }

    [Theory]
    [InlineData("456", "")]
    [InlineData("456", "   ")]
    [InlineData("123", "same as posted")]
    [InlineData("12", "too short")]
    public async Task Correct_IsRefused_WithoutAReason_OrANewValidResult(string numbers, string reason)
    {
        await _sut.PostResultAsync(Pick3Drawing, "123", "manager1", default);

        (await _sut.CorrectResultAsync(Pick3Drawing, numbers, reason, "admin", default)).ErrorCode.Should().Be("INVALID_REQUEST");
        (await _sut.CorrectResultAsync(Pick3Drawing, "456", new string('x', LotteryGradingService.MaxReasonLength + 1), "admin", default))
            .ErrorCode.Should().Be("INVALID_REQUEST");
        (await _db.DrawingDetails.AsNoTracking().SingleAsync(d => d.Id == Pick3Drawing)).Should()
            .BeEquivalentTo(new { WinningNumbers = "123", ResultVersion = 1 });
    }

    [Fact]
    public async Task Correct_WithoutAPostedResult_OrForAnUnknownDrawing_IsRefused()
    {
        (await _sut.CorrectResultAsync(Pick3Drawing, "123", "x", "admin", default)).ErrorCode.Should().Be("RESULT_NOT_POSTED");
        (await _sut.CorrectResultAsync(999, "123", "x", "admin", default)).ErrorCode.Should().Be("NOT_FOUND");
    }

    [Fact]
    public async Task Correct_WhenTheResultChangedMeanwhile_IsRefused_AndMovesNoMoney()
    {
        var databaseName = Guid.NewGuid().ToString();
        DbContextOptions<LotteryDbContext> Options(params Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor[] interceptors) =>
            new DbContextOptionsBuilder<LotteryDbContext>().UseInMemoryDatabase(databaseName).AddInterceptors(interceptors).Options;
        await using (var seed = new LotteryDbContext(Options()))
        {
            seed.Database.EnsureCreated();
            seed.DrawingDetails.Add(new DrawingDetail
            {
                Id = 60, LotteryGameId = 1, Name = "Race", DrawingDate = Now.AddHours(-1), WinningNumbers = "123", ResultVersion = 1
            });
            await seed.SaveChangesAsync();
        }

        await using var db = new LotteryDbContext(Options(new RivalResultInterceptor(() => new LotteryDbContext(Options()), 60, "777")));
        var sut = new LotteryGradingService(db, _ledger.Object, new FixedClock(Now), NullLogger<LotteryGradingService>.Instance);

        (await sut.CorrectResultAsync(60, "456", "wrong draw", "admin", default)).ErrorCode.Should().Be("CONFLICT");

        // The rival's result stands. (On SQL Server the correction row is rolled back with the
        // failed update in one transaction; the in-memory provider has no transactions.)
        await using var check = new LotteryDbContext(Options());
        (await check.DrawingDetails.SingleAsync(d => d.Id == 60)).WinningNumbers.Should().Be("777");
        _credits.Should().BeEmpty();
        _debits.Should().BeEmpty();
    }

    // ── Request ticket limit and the background round ──────────────────────────

    [Fact]
    public async Task PostResult_StopsAtTheRequestTicketLimit_AndTheWorkerRoundFinishes()
    {
        var sut = new LotteryGradingService(_db, _ledger.Object, new FixedClock(Now), NullLogger<LotteryGradingService>.Instance,
            Microsoft.Extensions.Options.Options.Create(new LotteryGradingOptions { MaxTicketsPerRequest = 3 }));
        for (var i = 0; i < 5; i++) AddTicket(Pick3Drawing, customerId: 7, Pick(1, 2, i, prize: 10m));

        var posted = await sut.PostResultAsync(Pick3Drawing, "120", "manager1", default);

        posted.Value.Should().BeEquivalentTo(new { TicketsGraded = 3, Winners = 1, TicketsRemaining = 2 });
        (await _db.LotteryTickets.CountAsync(t => t.Status == TicketStatus.Pending)).Should().Be(2);

        (await sut.GradeOutstandingDrawingsAsync(10, 0, default)).Should().Equal(Pick3Drawing);
        (await _db.LotteryTickets.CountAsync(t => t.Status == TicketStatus.Pending)).Should().Be(0);
        (await sut.GradeOutstandingDrawingsAsync(10, 0, default)).Should().BeEmpty("nothing is left");
        _credits.Should().ContainSingle();
    }

    [Fact]
    public async Task WorkerRound_ReGradesAfterACorrection_AndIgnoresDrawingsWithoutAResult()
    {
        var sut = new LotteryGradingService(_db, _ledger.Object, new FixedClock(Now), NullLogger<LotteryGradingService>.Instance,
            Microsoft.Extensions.Options.Options.Create(new LotteryGradingOptions { MaxTicketsPerRequest = 1 }));
        var first = AddTicket(Pick3Drawing, customerId: 7, Pick(1, 2, 3, prize: 100m));
        var second = AddTicket(Pick3Drawing, customerId: 8, Pick(4, 5, 6, prize: 100m));
        AddTicket(Pick4Drawing, customerId: 9, Pick(1, 2, 3, 4, prize: 100m));   // no result yet
        await sut.PostResultAsync(Pick3Drawing, "123", "manager1", default);
        await sut.GradeOutstandingDrawingsAsync(10, 0, default);
        (await sut.GradeOutstandingDrawingsAsync(10, afterDrawingId: Pick3Drawing, default)).Should().BeEmpty();

        var corrected = await sut.CorrectResultAsync(Pick3Drawing, "456", "wrong draw", "admin", default);
        corrected.Value!.TicketsRemaining.Should().Be(1);

        (await sut.GradeOutstandingDrawingsAsync(10, 0, default)).Should().Equal(Pick3Drawing);
        var tickets = await _db.LotteryTickets.AsNoTracking().ToDictionaryAsync(t => t.Id);
        tickets[first].Should().BeEquivalentTo(new { Status = TicketStatus.Lost, GradedVersion = 2 });
        tickets[second].Should().BeEquivalentTo(new { Status = TicketStatus.Won, GradedVersion = 2 });
        tickets.Values.Count(t => t.Status == TicketStatus.Pending).Should().Be(1, "the Pick 4 drawing has no result");
    }

    [Fact]
    public void TicketPayout_SumsWinningPrizes_ToTheCent()
    {
        LotteryPickEntry[] picks = [Pick(1, 2, 3, prize: 16.665m), Pick(1, 2, 3, prize: 16.665m), Pick(3, 2, 1, prize: 500m)];

        LotteryGradingService.TicketPayout(picks, "123").Should().Be(33.33m);
        LotteryGradingService.TicketPayout(picks, "999").Should().Be(0m);
    }

    private void AcceptDebits() =>
        _ledger.Setup(l => l.DebitAsync(It.IsAny<string>(), It.IsAny<LedgerCustomer>(), It.IsAny<decimal>(),
                It.IsAny<LedgerEntryType>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback((string reference, LedgerCustomer customer, decimal amount, LedgerEntryType _, string? _, CancellationToken _) =>
                _debits.Add((reference, customer.Id!.Value, amount)))
            .ReturnsAsync(LedgerResult.Ok);

    private long AddTicket(long drawingId, int customerId, params LotteryPickEntry[] picks)
    {
        var ticket = new LotteryTicket
        {
            DrawingDetailId = drawingId, CustomerId = customerId, DateToPlay = Now.Date, EventDate = Now,
            Total = picks.Sum(p => p.Cost), Description = "test", PurchasedAt = Now.AddDays(-1), Picks = picks
        };
        _db.LotteryTickets.Add(ticket);
        _db.SaveChanges();
        _db.ChangeTracker.Clear();
        return ticket.Id;
    }

    private static LotteryPickEntry Pick(int n1, int n2, int n3, decimal prize, PickType type = PickType.Straight) =>
        Pick(n1, n2, n3, 0, prize, type);

    private static LotteryPickEntry Pick(int n1, int n2, int n3, int n4, decimal prize, PickType type = PickType.Straight) => new()
    {
        Number1 = n1, Number2 = n2, Number3 = n3, Number4 = n4, PickType = type,
        PlayCount = 1, Amount = 1m, Cost = 1m, Prize = prize
    };

    public void Dispose() => _db.Dispose();

    /// <summary>Before the first save, posts another result for the drawing from a second context.</summary>
    private sealed class RivalResultInterceptor(Func<LotteryDbContext> otherContext, long drawingId, string numbers)
        : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
    {
        private bool _done;

        public override async ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
            Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!_done)
            {
                _done = true;
                await using var other = otherContext();
                var drawing = await other.DrawingDetails.SingleAsync(d => d.Id == drawingId, cancellationToken);
                drawing.WinningNumbers = numbers;
                await other.SaveChangesAsync(cancellationToken);
            }
            return result;
        }
    }

    private sealed class FixedClock(DateTime utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utcNow);
    }
}
