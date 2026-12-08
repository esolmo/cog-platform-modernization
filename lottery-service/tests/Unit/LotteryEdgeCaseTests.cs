using System.Security.Claims;
using Cog.ServiceDefaults.Ledger;
using FluentAssertions;
using LotteryService.Combinatorics;
using LotteryService.Controllers;
using LotteryService.Data;
using LotteryService.Entities;
using LotteryService.Models;
using LotteryService.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace LotteryService.Tests.Unit;

/// <summary>Purchase validation, ledger refusals, refunds and ticket queries beyond the happy path.</summary>
public class LotteryServiceEdgeCaseTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc);
    private const long Drawing = 1;
    private readonly string _database = Guid.NewGuid().ToString();
    private readonly LotteryDbContext _db;
    private readonly Mock<IAccountsLedgerClient> _ledger = new();

    public LotteryServiceEdgeCaseTests()
    {
        _db = Context();
        _db.Database.EnsureCreated();
        _db.DrawingDetails.Add(new DrawingDetail
        {
            Id = Drawing, LotteryGameId = 1, Name = "Morning Draw", DrawingDate = Now.AddHours(6),
            TimeZoneId = "UTC", MinutesToDraw = 5, IsActive = true,
        });
        _db.SaveChanges();
        LedgerAnswers(LedgerResult.Ok);
    }

    public void Dispose() => _db.Dispose();

    private LotteryDbContext Context(params IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<LotteryDbContext>().UseInMemoryDatabase(_database).AddInterceptors(interceptors).Options);

    private LotteryGameService Service(LotteryDbContext? db = null, DateTime? now = null) =>
        new(db ?? _db, _ledger.Object, new FixedClock(now ?? Now), NullLogger<LotteryGameService>.Instance);

    private void LedgerAnswers(LedgerResult result) =>
        _ledger.Setup(l => l.DebitAsync(It.IsAny<string>(), It.IsAny<LedgerCustomer>(), It.IsAny<decimal>(),
                It.IsAny<LedgerEntryType>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(result);

    private static PurchaseRequest Request(PickType type = PickType.Straight, params PickRequest[] picks) =>
        new(Drawing, Now.Date, type, picks.Length == 0 ? [new PickRequest(1, 2, 3, 0, 1m)] : [.. picks]);

    public static TheoryData<string, PurchaseRequest> Invalid => new()
    {
        { "DrawingDetailId", Request() with { DrawingDetailId = 0 } },
        { "pick type",       Request() with { PickType = (PickType)9 } },
        { "At least one",    Request() with { Picks = null! } },
        { "At least one",    Request() with { Picks = [] } },
        { "cannot be empty", Request() with { Picks = [null!] } },
        { "at most 50",      Request() with { Picks = Enumerable.Repeat(new PickRequest(1, 2, 3, 0, 1m), 51).ToList() } },
        { "pick amount",     Request(PickType.Straight, new PickRequest(1, 2, 3, 0, 1.005m)) },
        { "pick amount",     Request(PickType.Straight, new PickRequest(1, 2, 3, 0, 1000.01m)) },
        { "pick amount",     Request(PickType.Straight, new PickRequest(1, 2, 3, 0, 0m)) },
        { "single digits",   Request(PickType.Straight, new PickRequest(1, 2, 10, 0, 1m)) },
        { "single digits",   Request(PickType.Straight, new PickRequest(-1, 2, 3, 0, 1m)) },
    };

    [Theory]
    [MemberData(nameof(Invalid))]
    public async Task AMalformedRequest_IsRefusedBeforeAnythingIsCharged(string message, PurchaseRequest request)
    {
        var purchase = await Service().PurchaseTicketAsync(1, 0, request);
        var preview = await Service().PreviewPicksAsync(request);

        purchase.ErrorCode.Should().Be("INVALID_REQUEST");
        purchase.Error.Should().Contain(message);
        preview.ErrorCode.Should().Be("INVALID_REQUEST");
        _ledger.VerifyNoOtherCalls();
    }

    [Fact]
    public void ThePickLimits_AreAccepted()
    {
        var picks = Enumerable.Repeat(new PickRequest(0, 9, 9, 9, 1000m), LotteryGameService.MaxPicksPerTicket).ToList();

        LotteryGameService.Validate(Request() with { Picks = picks }).Should().BeNull();
    }

    [Fact]
    public async Task ALedgerRefusal_IsPassedOn_WithItsReason()
    {
        LedgerAnswers(new LedgerResult(LedgerOutcome.Rejected, "ON_HOLD", "Account is on hold."));

        var result = await Service().PurchaseTicketAsync(1, 0, Request());

        result.ErrorCode.Should().Be("LEDGER_REJECTED");
        result.Error.Should().Be("Account is on hold.");
        (await _db.LotteryTickets.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task ALedgerRefusal_WithoutAReason_StillSaysItWasRefused()
    {
        LedgerAnswers(new LedgerResult(LedgerOutcome.Rejected));

        (await Service().PurchaseTicketAsync(1, 0, Request())).Error.Should().Be("The purchase was refused.");
    }

    private sealed class FailingSave : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default) =>
            throw new DbUpdateException("disk full");
    }

    private void ChargeAndRecordTheReference(Action? afterDebit = null)
    {
        _ledger.Setup(l => l.DebitAsync(It.IsAny<string>(), It.IsAny<LedgerCustomer>(), 1m,
                It.IsAny<LedgerEntryType>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback<string, LedgerCustomer, decimal, LedgerEntryType, string?, CancellationToken>((reference, _, _, _, _, _) =>
            {
                _debitReference = reference;
                afterDebit?.Invoke();
            })
            .ReturnsAsync(LedgerResult.Ok);
        _ledger.Setup(l => l.CreditAsync(It.IsAny<string>(), It.IsAny<LedgerCustomer>(), It.IsAny<decimal>(),
                It.IsAny<LedgerEntryType>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(LedgerResult.Ok);
    }

    private string? _debitReference;

    private void RefundedOnce() =>
        _ledger.Verify(l => l.CreditAsync($"{_debitReference}:refund", It.Is<LedgerCustomer>(c => c == LedgerCustomer.ById(7)), 1m,
            LedgerEntryType.ManualCorrection, "Lottery purchase reversed", CancellationToken.None), Times.Once);

    [Fact]
    public async Task WhenTheTicketCannotBeStored_TheDebitIsRefunded_AndTheErrorSurfaces()
    {
        ChargeAndRecordTheReference();
        await using var failing = Context(new FailingSave());

        var purchase = () => Service(failing).PurchaseTicketAsync(7, 0, Request());

        await purchase.Should().ThrowAsync<DbUpdateException>();
        RefundedOnce();
    }

    [Fact]
    public async Task ARequestCancelledAfterTheDebit_IsStillRefunded()
    {
        using var cancelled = new CancellationTokenSource();
        ChargeAndRecordTheReference(afterDebit: cancelled.Cancel);
        await using var failing = Context(new FailingSave());

        var purchase = () => Service(failing).PurchaseTicketAsync(7, 0, Request(), cancelled.Token);

        await purchase.Should().ThrowAsync<Exception>();
        RefundedOnce();
    }

    [Fact]
    public async Task CustomerTickets_AreBoundedByPurchaseTime_InUtc()
    {
        foreach (var hour in new[] { 8, 9, 10 })
            (await Service(now: Now.Date.AddHours(hour)).PurchaseTicketAsync(1, 0, Request())).IsSuccess.Should().BeTrue();

        var service = Service();
        // 09:00 UTC given as 11:00 +02:00 (arrives as a Local time).
        var nineUtcWithOffset = new DateTimeOffset(DateTime.SpecifyKind(Now.Date.AddHours(11), DateTimeKind.Unspecified), TimeSpan.FromHours(2)).LocalDateTime;
        var nineUnspecified = DateTime.SpecifyKind(Now.Date.AddHours(9), DateTimeKind.Unspecified);

        (await service.GetCustomerTicketsAsync(1, nineUtcWithOffset, null)).Should().HaveCount(2);
        (await service.GetCustomerTicketsAsync(1, null, nineUnspecified)).Should().HaveCount(2);
        (await service.GetCustomerTicketsAsync(1, nineUnspecified, nineUnspecified)).Single().PurchasedAt.Hour.Should().Be(9);
        (await service.GetCustomerTicketsAsync(1, null, null)).Select(t => t.PurchasedAt).Should().BeInDescendingOrder();
    }

    [Theory]
    [InlineData(DateTimeKind.Utc)]
    [InlineData(DateTimeKind.Unspecified)]
    public void ToUtc_KeepsTheClockTime_WhenThereIsNoOffset(DateTimeKind kind)
    {
        var value = DateTime.SpecifyKind(new DateTime(2026, 6, 1, 9, 30, 0), kind);

        var utc = LotteryGameService.ToUtc(value);

        utc.Kind.Should().Be(DateTimeKind.Utc);
        utc.TimeOfDay.Should().Be(new TimeSpan(9, 30, 0));
    }

    private sealed class FixedClock(DateTime utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utcNow);
    }
}

/// <summary>The permutation enumerator behind boxed picks.</summary>
public class PermutationEdgeCaseTests
{
    [Fact]
    public void RepeatedDigits_AreArrangedOnlyInDistinctOrders()
    {
        var permutations = new Permutations<int>([1, 2, 1]);

        permutations.Count.Should().Be(3);
        permutations.Select(p => string.Concat(p)).Should().Equal("112", "121", "211");
    }

    [Fact]
    public void WithRepetition_TreatsEqualDigitsAsDistinct()
    {
        var permutations = new Permutations<int>([1, 1, 2], GenerateOption.WithRepetition);

        permutations.Count.Should().Be(6);
        permutations.Should().HaveCount(6);
    }

    [Fact]
    public void FourOfAKind_HasOneArrangement()
    {
        new Permutations<int>([7, 7, 7, 7]).Select(p => string.Concat(p)).Should().Equal("7777");
    }

    [Fact]
    public void ASingleValue_AndAnEmptyList_HaveOneArrangement()
    {
        new Permutations<int>([5]).Should().ContainSingle().Which.Should().Equal(5);
        new Permutations<int>([]).Count.Should().Be(1);
    }

    [Fact]
    public void TheEnumerator_CanBeReset_AndRefusesCurrentOutsideTheSet()
    {
        using var enumerator = new Permutations<int>([1, 2]).GetEnumerator();
        var current = () => enumerator.Current;

        current.Should().Throw<InvalidOperationException>();
        enumerator.MoveNext().Should().BeTrue();
        enumerator.MoveNext().Should().BeTrue();
        enumerator.MoveNext().Should().BeFalse();
        enumerator.MoveNext().Should().BeFalse();
        current.Should().Throw<InvalidOperationException>();

        enumerator.Reset();
        enumerator.MoveNext().Should().BeTrue();
        enumerator.Current.Should().Equal(1, 2);
    }

    [Fact]
    public void TheNonGenericEnumerator_YieldsTheSameArrangements()
    {
        System.Collections.IEnumerable permutations = new Permutations<int>([3, 1, 2]);

        permutations.Cast<IList<int>>().Should().HaveCount(6);
        var enumerator = permutations.GetEnumerator();
        enumerator.MoveNext();
        enumerator.Current.Should().BeAssignableTo<IList<int>>().Which.Should().Equal(1, 2, 3);
    }

    [Theory]
    [InlineData(1, new int[0])]
    [InlineData(12, new[] { 2, 2, 3 })]
    [InlineData(47, new[] { 47 })]
    [InlineData(53, new[] { 53 })]
    [InlineData(106, new[] { 2, 53 })]
    public void Factor_SplitsIntoPrimes_IncludingOnesBeyondTheTable(int value, int[] primes) =>
        SmallPrimeUtility.Factor(value).Should().Equal(primes);
}

/// <summary>How the controllers answer each service outcome and caller.</summary>
public class LotteryControllerTests
{
    private readonly Mock<ILotteryService> _lottery = new();

    private static ClaimsPrincipal User(string userType, string role, int? domainId = null)
    {
        var claims = new List<Claim> { new("sub", "1"), new("login_name", "u1"), new("user_type", userType), new(ClaimTypes.Role, role) };
        if (domainId is not null) claims.Add(new Claim("domain_id", domainId.Value.ToString()));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Test"));
    }

    private static readonly ClaimsPrincipal Customer = User("Customer", "CustomerWeb", 5);
    private static readonly ClaimsPrincipal Agent = User("Agent", "Agent", 9);
    private static readonly ClaimsPrincipal Manager = User("Employee", "LotteryManager");

    private TicketsController Tickets(ClaimsPrincipal user) => new(_lottery.Object)
    {
        ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } },
    };

    private static readonly PurchaseRequest Request = new(1, DateTime.UtcNow, PickType.Straight, [new PickRequest(1, 2, 3, 0, 1m)]);

    [Theory]
    [InlineData("DRAWING_NOT_FOUND", StatusCodes.Status404NotFound)]
    [InlineData("DRAWING_EXPIRED", StatusCodes.Status422UnprocessableEntity)]
    [InlineData("SALES_CLOSED", StatusCodes.Status422UnprocessableEntity)]
    [InlineData("PLAY_DATE_MISMATCH", StatusCodes.Status422UnprocessableEntity)]
    [InlineData("DATE_OUT_OF_RANGE", StatusCodes.Status422UnprocessableEntity)]
    [InlineData("INSUFFICIENT_BALANCE", StatusCodes.Status422UnprocessableEntity)]
    [InlineData("LEDGER_REJECTED", StatusCodes.Status422UnprocessableEntity)]
    [InlineData("ACCOUNTS_UNAVAILABLE", StatusCodes.Status503ServiceUnavailable)]
    [InlineData("INVALID_REQUEST", StatusCodes.Status400BadRequest)]
    public async Task Purchase_MapsEachRefusalToItsStatus(string code, int status)
    {
        _lottery.Setup(l => l.PurchaseTicketAsync(5, 0, Request, default))
            .ReturnsAsync(LotteryService.Common.Result<TicketDto>.Failure("no", code));

        var result = (ObjectResult)await Tickets(Customer).Purchase(Request, default);

        result.StatusCode.Should().Be(status);
        result.Value.Should().BeEquivalentTo(new { error = "no", code });
    }

    [Fact]
    public async Task GetTicket_ByAManager_SeesAnyTicket()
    {
        await Tickets(Manager).GetTicket(42, default);

        _lottery.Verify(l => l.GetTicketAsync(42, null, default), Times.Once);
    }

    [Fact]
    public async Task GetTicket_ByACustomer_IsLimitedToTheirOwn()
    {
        (await Tickets(Customer).GetTicket(42, default)).Should().BeOfType<NotFoundResult>();

        _lottery.Verify(l => l.GetTicketAsync(42, 5, default), Times.Once);
    }

    [Fact]
    public async Task GetTicket_ByAnyOtherLogin_IsNotFound_WithoutALookup()
    {
        (await Tickets(Agent).GetTicket(42, default)).Should().BeOfType<NotFoundResult>();
        _lottery.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task MyTickets_ForANonCustomer_IsEmpty_WithoutALookup()
    {
        var result = (OkObjectResult)await Tickets(Agent).GetMyTickets(null, null, default);

        result.Value.Should().BeAssignableTo<IEnumerable<TicketDto>>().Which.Should().BeEmpty();
        _lottery.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("DRAWING_NOT_FOUND", typeof(NotFoundObjectResult))]
    [InlineData("INVALID_REQUEST", typeof(BadRequestObjectResult))]
    public async Task Preview_MapsRefusals(string code, Type expected)
    {
        _lottery.Setup(l => l.PreviewPicksAsync(Request, default))
            .ReturnsAsync(LotteryService.Common.Result<List<PickEntryDto>>.Failure("no", code));

        (await Tickets(Customer).PreviewPicks(Request, default)).Should().BeOfType(expected);
    }

    [Fact]
    public async Task GetGame_ShowsAGame_AndAnUnknownIdIsNotFound()
    {
        await using var db = new LotteryDbContext(new DbContextOptionsBuilder<LotteryDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Database.EnsureCreated();
        var games = new GamesController(db, _lottery.Object, Mock.Of<ILotteryPrizeService>());

        ((OkObjectResult)await games.GetGame(1, default)).Value.As<LotteryGameDto>().GameType.Should().Be(LotteryGameType.Pick3);
        (await games.GetGame(999, default)).Should().BeOfType<NotFoundResult>();
    }
}

/// <summary>The worker's timer loop and shutdown.</summary>
public class LotteryGradingWorkerLoopTests
{
    [Fact]
    public async Task TheWorker_RunsRoundsOnItsInterval_AndStopsCleanly()
    {
        var rounds = new SemaphoreSlim(0);
        var grading = new Mock<ILotteryGradingService>();
        grading.Setup(g => g.GradeOutstandingDrawingsAsync(It.IsAny<int>(), It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .Callback(() => rounds.Release())
            .ReturnsAsync([]);
        var services = new ServiceCollection().AddScoped(_ => grading.Object).BuildServiceProvider();
        var worker = new LotteryGradingWorker(services.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new LotteryGradingOptions { WorkerIntervalSeconds = 1, WorkerDrawingsPerRound = 3 }),
            TimeProvider.System, NullLogger<LotteryGradingWorker>.Instance);

        await worker.StartAsync(CancellationToken.None);
        (await rounds.WaitAsync(TimeSpan.FromSeconds(10))).Should().BeTrue("a round runs after one interval");
        await worker.StopAsync(CancellationToken.None);

        worker.ExecuteTask!.IsCompletedSuccessfully.Should().BeTrue();
    }

    [Fact]
    public async Task ARoundCancelledByShutdown_EndsQuietly()
    {
        using var shutdown = new CancellationTokenSource();
        var grading = new Mock<ILotteryGradingService>();
        grading.Setup(g => g.GradeOutstandingDrawingsAsync(It.IsAny<int>(), It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .Returns<int, long, CancellationToken>(async (_, _, ct) => { await shutdown.CancelAsync(); ct.ThrowIfCancellationRequested(); return []; });
        var services = new ServiceCollection().AddScoped(_ => grading.Object).BuildServiceProvider();
        var worker = new LotteryGradingWorker(services.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new LotteryGradingOptions { WorkerIntervalSeconds = 60 }), TimeProvider.System,
            NullLogger<LotteryGradingWorker>.Instance);

        var round = () => worker.RunRoundAsync(shutdown.Token);

        await round.Should().NotThrowAsync();
    }
}
