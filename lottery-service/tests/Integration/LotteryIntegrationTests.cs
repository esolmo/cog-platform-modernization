using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using Cog.ServiceDefaults.Ledger;
using FluentAssertions;
using LotteryService.Data;
using LotteryService.Entities;
using LotteryService.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using Testcontainers.MsSql;
using Xunit;

namespace LotteryService.Tests.Integration;

[Collection("Lottery Integration")]
public class LotteryIntegrationTests : IAsyncLifetime
{
    private readonly LotteryApiFactory _factory;
    private HttpClient _client = null!;

    public LotteryIntegrationTests(LotteryApiFactory factory)
    {
        _factory = factory;
    }

    public async Task InitializeAsync()
    {
        _client = _factory.CreateClient();
        await _factory.ResetDatabaseAsync();
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", _factory.GenerateTestJwt());
    }

    public Task DisposeAsync() => Task.CompletedTask;

    // ── GET /api/lottery/games ────────────────────────────────────────────────────

    [Fact]
    public async Task GetGames_Returns200WithSeededGames()
    {
        var response = await _client.GetAsync("/api/lottery/games");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var games = await response.Content.ReadFromJsonAsync<List<GameSummary>>();
        games!.Should().HaveCountGreaterOrEqualTo(2); // Pick3 + Pick4 from seed
    }

    // ── GET /api/lottery/games/{id}/drawings ──────────────────────────────────────

    [Fact]
    public async Task GetOpenDrawings_Returns200()
    {
        await _factory.SeedDrawingAsync(LotteryGameType.Pick3);
        var response = await _client.GetAsync("/api/lottery/games/1/drawings");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var drawings = await response.Content.ReadFromJsonAsync<List<DrawingSummary>>();
        drawings!.Should().NotBeEmpty();
    }

    [Fact]
    public async Task GetOpenDrawings_ListsOnlyDrawingsThatCanBeBought()
    {
        var open = await _factory.SeedDrawingAsync(LotteryGameType.Pick3);
        var pastCutoff = await _factory.SeedDrawingAsync(LotteryGameType.Pick3, fromNow: TimeSpan.FromMinutes(30)); // cutoff is 60 min
        var tooFarAhead = await _factory.SeedDrawingAsync(LotteryGameType.Pick3,
            fromNow: TimeSpan.FromDays(LotteryGameService.MaxAdvancePlayDays + 1));

        var drawings = await _client.GetFromJsonAsync<List<DrawingSummary>>("/api/lottery/games/1/drawings");

        drawings!.Select(d => (long)d.Id).Should().Contain(open.Id)
            .And.NotContain([pastCutoff.Id, tooFarAhead.Id]);
    }

    [Fact]
    public async Task PurchaseTicket_TooFarAhead_Returns422()
    {
        var drawing = await _factory.SeedDrawingAsync(LotteryGameType.Pick3,
            fromNow: TimeSpan.FromDays(LotteryGameService.MaxAdvancePlayDays + 1));

        var response = await _client.PostAsJsonAsync("/api/lottery/tickets", new
        {
            DrawingDetailId = drawing.Id, DateToPlay = drawing.PlayDate, PickType = 1,
            Picks = new[] { new { Number1 = 5, Number2 = 5, Number3 = 5, Amount = 1m } }
        });

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await response.Content.ReadFromJsonAsync<PurchaseError>())!.Code.Should().Be("DATE_OUT_OF_RANGE");
    }

    // ── POST /api/lottery/tickets ─────────────────────────────────────────────────

    [Fact]
    public async Task PurchaseTicket_StraightPick3_Returns201()
    {
        var drawing = await _factory.SeedDrawingAsync(LotteryGameType.Pick3);

        var response = await _client.PostAsJsonAsync("/api/lottery/tickets", new
        {
            DrawingDetailId = drawing.Id,
            DateToPlay = drawing.PlayDate,
            PickType = 1, // Straight
            Picks = new[]
            {
                new { Number1 = 1, Number2 = 2, Number3 = 3, Amount = 1m }
            }
        });

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var ticket = await response.Content.ReadFromJsonAsync<TicketResponse>();
        ticket!.Picks.Should().HaveCount(1); // straight = 1 entry per pick
    }

    [Fact]
    public async Task PurchaseTicket_BoxedPick3_ExpandsToSixPermutations()
    {
        var drawing = await _factory.SeedDrawingAsync(LotteryGameType.Pick3);

        var response = await _client.PostAsJsonAsync("/api/lottery/tickets", new
        {
            DrawingDetailId = drawing.Id,
            DateToPlay = drawing.PlayDate,
            PickType = 2, // Boxed
            Picks = new[]
            {
                new { Number1 = 1, Number2 = 2, Number3 = 3, Amount = 6m }
            }
        });

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var ticket = await response.Content.ReadFromJsonAsync<TicketResponse>();
        ticket!.Picks.Should().HaveCount(6); // 3! = 6 permutations
        ticket.Picks.Should().AllSatisfy(p => p.Amount.Should().Be(1m)); // 6 / 6
    }

    [Fact]
    public async Task PurchaseTicket_BoxedPick4_Expands24Permutations()
    {
        var drawing = await _factory.SeedDrawingAsync(LotteryGameType.Pick4);

        var response = await _client.PostAsJsonAsync("/api/lottery/tickets", new
        {
            DrawingDetailId = drawing.Id,
            DateToPlay = drawing.PlayDate,
            PickType = 2, // Boxed
            Picks = new[]
            {
                new { Number1 = 1, Number2 = 2, Number3 = 3, Number4 = 4, Amount = 24m }
            }
        });

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var ticket = await response.Content.ReadFromJsonAsync<TicketResponse>();
        ticket!.Picks.Should().HaveCount(24); // 4! = 24 permutations
    }

    [Fact]
    public async Task PurchaseTicket_ClosedDrawing_Returns422()
    {
        var drawing = await _factory.SeedDrawingAsync(LotteryGameType.Pick3, isOpen: false);

        var response = await _client.PostAsJsonAsync("/api/lottery/tickets", new
        {
            DrawingDetailId = drawing.Id,
            DateToPlay = drawing.PlayDate,
            PickType = 1,
            Picks = new[] { new { Number1 = 5, Number2 = 5, Number3 = 5, Amount = 1m } }
        });

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task PurchaseTicket_ForAnotherDayThanTheDrawings_Returns422_AndStoresNothing()
    {
        var drawing = await _factory.SeedDrawingAsync(LotteryGameType.Pick3);

        var response = await _client.PostAsJsonAsync("/api/lottery/tickets", new
        {
            DrawingDetailId = drawing.Id,
            DateToPlay = drawing.PlayDate.AddDays(1),
            PickType = 1,
            Picks = new[] { new { Number1 = 5, Number2 = 5, Number3 = 5, Amount = 1m } }
        });

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await response.Content.ReadFromJsonAsync<PurchaseError>())!.Code.Should().Be("PLAY_DATE_MISMATCH");
        var mine = await _client.GetFromJsonAsync<List<TicketSummary>>("/api/lottery/tickets/my");
        mine.Should().BeEmpty();
    }

    [Fact]
    public async Task PurchaseTicket_ByAgentLogin_Returns403()
    {
        // An agent's domain_id is an agent id, never a customer id (review finding #10).
        var drawing = await _factory.SeedDrawingAsync(LotteryGameType.Pick3);
        using var agentClient = _factory.CreateClient();
        agentClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", _factory.GenerateTestJwt("Agent", "Agent"));

        var response = await agentClient.PostAsJsonAsync("/api/lottery/tickets", new
        {
            DrawingDetailId = drawing.Id, DateToPlay = drawing.PlayDate, PickType = 1,
            Picks = new[] { new { Number1 = 1, Number2 = 2, Number3 = 3, Amount = 1m } }
        });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task PreviewPicks_IsAPost_AndExpandsBoxedPicks()
    {
        var drawing = await _factory.SeedDrawingAsync(LotteryGameType.Pick3);
        var response = await _client.PostAsJsonAsync("/api/lottery/tickets/preview", new
        {
            DrawingDetailId = drawing.Id, DateToPlay = drawing.PlayDate, PickType = 2,
            Picks = new[] { new { Number1 = 1, Number2 = 2, Number3 = 3, Amount = 6m } }
        });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<List<object>>())!.Should().HaveCount(6);
    }

    // ── PUT /api/lottery/drawings/{id}/result, POST .../grade ────────────────────

    [Fact]
    public async Task Result_PostedByALotteryManager_GradesTheTickets_AndPaysTheWinner()
    {
        var drawing = await _factory.SeedDrawingAsync(LotteryGameType.Pick3);
        var winner = await BuyAsync(drawing, 1, 2, 3, amount: 2m);
        var loser = await BuyAsync(drawing, 3, 2, 1, amount: 1m);
        await _factory.MoveDrawingToThePastAsync(drawing.Id);

        var manager = ClientFor(_factory.GenerateTestJwt(userType: "Employee", role: "LotteryManager"));
        var response = await manager.PutAsJsonAsync($"/api/lottery/drawings/{drawing.Id}/result", new { WinningNumbers = "123" });

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var summary = await response.Content.ReadFromJsonAsync<GradingSummary>();
        summary.Should().BeEquivalentTo(new GradingSummary(drawing.Id, "123", 2, 1, 200m, 0));
        _factory.Ledger.Credits.Should().ContainSingle()
            .Which.Should().Be(($"lottery:ticket:{winner}:payout", 1, 200m));

        var listed = await manager.GetFromJsonAsync<List<RecentDrawing>>("/api/lottery/drawings/results");
        listed!.Should().ContainSingle(d => d.Id == drawing.Id)
            .Which.Should().Be(new RecentDrawing(drawing.Id, "123", 2, 0));

        var mine = await _client.GetFromJsonAsync<GradedTicket>($"/api/lottery/tickets/{winner}");
        mine.Should().BeEquivalentTo(new { Status = "Won", Payout = 200m, WinningNumbers = "123" });
        (await _client.GetFromJsonAsync<GradedTicket>($"/api/lottery/tickets/{loser}"))!.Status.Should().Be("Lost");

        // The same result again is a retry: nothing is paid twice. Another result is refused.
        (await manager.PutAsJsonAsync($"/api/lottery/drawings/{drawing.Id}/result", new { WinningNumbers = "123" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await manager.PostAsync($"/api/lottery/drawings/{drawing.Id}/grade", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        _factory.Ledger.Credits.Should().ContainSingle();
        var changed = await manager.PutAsJsonAsync($"/api/lottery/drawings/{drawing.Id}/result", new { WinningNumbers = "999" });
        changed.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await changed.Content.ReadFromJsonAsync<PurchaseError>())!.Code.Should().Be("RESULT_ALREADY_POSTED");
    }

    [Fact]
    public async Task Result_CannotBePostedByACustomer_NorBeforeTheDraw()
    {
        var drawing = await _factory.SeedDrawingAsync(LotteryGameType.Pick3);

        (await _client.PutAsJsonAsync($"/api/lottery/drawings/{drawing.Id}/result", new { WinningNumbers = "123" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await _client.PostAsync($"/api/lottery/drawings/{drawing.Id}/grade", null))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await _client.GetAsync("/api/lottery/drawings/results")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var manager = ClientFor(_factory.GenerateTestJwt(userType: "Employee", role: "LotteryManager"));
        var early = await manager.PutAsJsonAsync($"/api/lottery/drawings/{drawing.Id}/result", new { WinningNumbers = "123" });
        early.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await early.Content.ReadFromJsonAsync<PurchaseError>())!.Code.Should().Be("DRAWING_NOT_HELD");
        (await manager.PutAsJsonAsync($"/api/lottery/drawings/{drawing.Id}/result", new { WinningNumbers = "12" }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await manager.PutAsJsonAsync("/api/lottery/drawings/999999/result", new { WinningNumbers = "123" }))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await manager.PostAsync($"/api/lottery/drawings/{drawing.Id}/grade", null))
            .StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Theory]
    [InlineData("Employee", "SuperAdmin", HttpStatusCode.OK)]        // staff with Lottery.Manage
    [InlineData("Employee", "Supervisor", HttpStatusCode.Forbidden)] // staff without it
    [InlineData("Agent", "MasterAgent", HttpStatusCode.Forbidden)]
    [InlineData("Customer", "CustomerWeb", HttpStatusCode.Forbidden)]
    public async Task LotteryManagement_FollowsTheLotteryManagePermission_ForStaffOnly(
        string userType, string role, HttpStatusCode expected)
    {
        var caller = ClientFor(_factory.GenerateTestJwt(userType: userType, role: role));

        (await caller.GetAsync("/api/lottery/drawings/results")).StatusCode.Should().Be(expected);
        (await caller.GetAsync("/api/lottery/games/prizes")).StatusCode.Should().Be(expected);
    }

    [Fact]
    public async Task Migration_RollbackIsRefused_OnceTicketsAreGraded()
    {
        var drawing = await _factory.SeedDrawingAsync(LotteryGameType.Pick3);
        await BuyAsync(drawing, 1, 2, 3, amount: 1m);
        await _factory.MoveDrawingToThePastAsync(drawing.Id);
        var manager = ClientFor(_factory.GenerateTestJwt(userType: "Employee", role: "LotteryManager"));
        (await manager.PutAsJsonAsync($"/api/lottery/drawings/{drawing.Id}/result", new { WinningNumbers = "123" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var rollback = () => _factory.MigrateToAsync("20260716221027_WidenTicketDescription");

        (await rollback.Should().ThrowAsync<SqlException>()).Which.Number.Should().Be(LotteryService.Migrations.AddTicketGrading.GradedDataError);
    }

    [Fact]
    public async Task Correction_ByAnAdmin_TakesBackTheWrongWin_AndIsRefusedToOthers()
    {
        var drawing = await _factory.SeedDrawingAsync(LotteryGameType.Pick3);
        var ticket = await BuyAsync(drawing, 1, 2, 3, amount: 1m);
        await _factory.MoveDrawingToThePastAsync(drawing.Id);
        var manager = ClientFor(_factory.GenerateTestJwt(userType: "Employee", role: "LotteryManager"));
        (await manager.PutAsJsonAsync($"/api/lottery/drawings/{drawing.Id}/result", new { WinningNumbers = "123" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var body = new { WinningNumbers = "321", Reason = "posted the wrong drawing" };
        (await manager.PutAsJsonAsync($"/api/lottery/drawings/{drawing.Id}/result/correction", body))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await _client.PutAsJsonAsync($"/api/lottery/drawings/{drawing.Id}/result/correction", body))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var admin = ClientFor(_factory.GenerateTestJwt(userType: "Employee", role: "Admin"));
        var response = await admin.PutAsJsonAsync($"/api/lottery/drawings/{drawing.Id}/result/correction", body);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        _factory.Ledger.Debits.Should().Contain(($"lottery:ticket:{ticket}:correction:v2", 1, 100m));
        (await _client.GetFromJsonAsync<GradedTicket>($"/api/lottery/tickets/{ticket}")).Should()
            .BeEquivalentTo(new { Status = "Lost", Payout = 0m, WinningNumbers = "321" });
        (await admin.PutAsJsonAsync($"/api/lottery/drawings/{drawing.Id}/result/correction", new { WinningNumbers = "321", Reason = "again" }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // The correction history cannot be rolled back.
        var rollback = () => _factory.MigrateToAsync(LotteryService.Migrations.AddTicketGrading.Id);
        (await rollback.Should().ThrowAsync<SqlException>()).Which.Number.Should().Be(LotteryService.Migrations.AddResultCorrections.CorrectedResultsError);
    }

    [Fact]
    public async Task Migration_RollsBackAndForward_WithoutGradingData()
    {
        await _factory.MigrateToAsync("20260716221027_WidenTicketDescription");
        await _factory.MigrateToAsync(LotteryService.Migrations.AddGamePrizes.Id);
        await _factory.MigrateToAsync(LotteryService.Migrations.AddGamePrizes.Id);   // already applied: no-op
        (await _client.GetFromJsonAsync<List<GameSummary>>("/api/lottery/games"))!
            .Should().AllSatisfy(g => g.StraightPrizeMultiplier.Should().Be(100m));
    }

    // ── GET /api/lottery/games/prizes, PUT /api/lottery/games/{id}/prizes ───────

    [Fact]
    public async Task Prizes_SetByALotteryManager_PayNewTickets_AndAreRefusedToCustomers()
    {
        var drawing = await _factory.SeedDrawingAsync(LotteryGameType.Pick3);
        var before = await BuyAsync(drawing, 1, 2, 3, amount: 1m);
        var manager = ClientFor(_factory.GenerateTestJwt(userType: "Employee", role: "LotteryManager"));
        var body = new { StraightPrizeMultiplier = 600m, BoxedPrizeMultiplier = 95.5m };

        (await _client.PutAsJsonAsync("/api/lottery/games/1/prizes", body)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await _client.GetAsync("/api/lottery/games/prizes")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await manager.PutAsJsonAsync("/api/lottery/games/1/prizes", new { StraightPrizeMultiplier = 0m, BoxedPrizeMultiplier = 100m }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await manager.PutAsJsonAsync("/api/lottery/games/99/prizes", body)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var response = await manager.PutAsJsonAsync("/api/lottery/games/1/prizes", body);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        (await manager.GetFromJsonAsync<List<GamePrizes>>("/api/lottery/games/prizes"))!.Single(g => g.Id == 1)
            .Should().BeEquivalentTo(new { StraightPrizeMultiplier = 600m, BoxedPrizeMultiplier = 95.5m }, o => o.ExcludingMissingMembers());
        (await _client.GetFromJsonAsync<List<GameSummary>>("/api/lottery/games"))!.Single(g => g.Id == 1)
            .StraightPrizeMultiplier.Should().Be(600m, "customers see what a game pays");

        var after = await BuyAsync(drawing, 1, 2, 3, amount: 1m);
        (await _client.GetFromJsonAsync<PricedTicket>($"/api/lottery/tickets/{after}"))!.Picks.Single().Prize.Should().Be(600m);
        (await _client.GetFromJsonAsync<PricedTicket>($"/api/lottery/tickets/{before}"))!.Picks.Single().Prize
            .Should().Be(100m, "a sold ticket keeps the prize it was bought with");

        // Changed prizes cannot be rolled back.
        var rollback = () => _factory.MigrateToAsync(LotteryService.Migrations.AddResultCorrections.Id);
        (await rollback.Should().ThrowAsync<SqlException>()).Which.Number.Should().Be(LotteryService.Migrations.AddGamePrizes.ChangedPrizesError);
    }

    private async Task<long> BuyAsync(LotteryApiFactory.SeededDrawing drawing, int n1, int n2, int n3, decimal amount)
    {
        var response = await _client.PostAsJsonAsync("/api/lottery/tickets", new
        {
            DrawingDetailId = drawing.Id, DateToPlay = drawing.PlayDate, PickType = 1,
            Picks = new[] { new { Number1 = n1, Number2 = n2, Number3 = n3, Amount = amount } }
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<TicketResponse>())!.Id;
    }

    private HttpClient ClientFor(string token)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    // ── GET /api/lottery/tickets/my ──────────────────────────────────────────────

    [Fact]
    public async Task GetCustomerTickets_Returns200()
    {
        var drawing = await _factory.SeedDrawingAsync(LotteryGameType.Pick3);
        await _client.PostAsJsonAsync("/api/lottery/tickets", new
        {
            DrawingDetailId = drawing.Id, DateToPlay = drawing.PlayDate, PickType = 1,
            Picks = new[] { new { Number1 = 7, Number2 = 7, Number3 = 7, Amount = 2m } }
        });

        var response = await _client.GetAsync("/api/lottery/tickets/my");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var tickets = await response.Content.ReadFromJsonAsync<List<TicketSummary>>();
        tickets!.Should().HaveCount(1);
    }

    // ── /health ───────────────────────────────────────────────────────────────────

    [Fact]
    public async Task HealthLive_Returns200()
    {
        var response = await _client.GetAsync("/health/live");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private record GameSummary(int Id, string Name, string GameType, decimal StraightPrizeMultiplier = 0, decimal BoxedPrizeMultiplier = 0);
    private record GamePrizes(int Id, decimal StraightPrizeMultiplier, decimal BoxedPrizeMultiplier, DateTime? PrizesUpdatedAt, string? PrizesUpdatedBy);
    private record PricedPick(decimal Prize);
    private record PricedTicket(long Id, List<PricedPick> Picks);
    private record DrawingSummary(int Id, string Name, bool IsOpen, DateTime DrawingTime);
    private record PickEntry(int Number1, int Number2, int Number3, int Number4, decimal Amount);
    private record TicketResponse(int Id, decimal Total, List<PickEntry> Picks);
    private record PurchaseError(string Error, string Code);
    private record TicketSummary(int Id, decimal Total);
    private record GradingSummary(long DrawingId, string WinningNumbers, int TicketsGraded, int Winners, decimal TotalPaid, int TicketsAwaitingPayout);
    private record RecentDrawing(long Id, string? WinningNumbers, int TicketCount, int PendingTicketCount);
    private record GradedTicket(long Id, string Status, decimal? Payout, string? WinningNumbers);
}

[CollectionDefinition("Lottery Integration")]
public class LotteryIntegrationCollection : ICollectionFixture<LotteryApiFactory> { }

public class LotteryApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly MsSqlContainer _sql = new MsSqlBuilder()
        .WithImage("mcr.microsoft.com/mssql/server:2022-latest")
        .WithPassword("Integration_Test_P@ss1")
        .Build();

    private int _drawingSeed;

    public async Task InitializeAsync() => await _sql.StartAsync();

    public new async Task DisposeAsync() => await _sql.DisposeAsync();

    private string GetTestConnectionString() => ConnectionStringFor("LotteryServiceTest");

    /// <summary>A connection string for another database on the same SQL container.</summary>
    public string ConnectionStringFor(string database) =>
        new SqlConnectionStringBuilder(_sql.GetConnectionString()) { InitialCatalog = database }.ConnectionString;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Jwt:SecretKey", TestSigningKey);
        // The background worker would grade drawings between a test's steps.
        builder.UseSetting("LotteryGrading:WorkerIntervalSeconds", "0");
        builder.ConfigureServices(services =>
        {
            var desc = services.SingleOrDefault(d =>
                d.ServiceType == typeof(DbContextOptions<LotteryDbContext>));
            if (desc != null) services.Remove(desc);

            services.AddDbContext<LotteryDbContext>(o => o.UseSqlServer(GetTestConnectionString()));

            // Avoid a real HTTP dependency on accounts-service in isolated integration tests.
            services.RemoveAll<IAccountsLedgerClient>();
            services.AddSingleton<IAccountsLedgerClient>(Ledger);
        });
    }

    public const string TestSigningKey = Cog.ServiceDefaults.Security.JwtSigningKeyGuard.DevelopmentSigningKey;

    /// <summary>Approves every call and records the credits (payouts).</summary>
    public RecordingLedger Ledger { get; } = new();

    public sealed class RecordingLedger : IAccountsLedgerClient
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<(string Reference, int CustomerId, decimal Amount)> _credits = new();
        private readonly System.Collections.Concurrent.ConcurrentQueue<(string Reference, int CustomerId, decimal Amount)> _debits = new();
        public IReadOnlyList<(string Reference, int CustomerId, decimal Amount)> Credits => [.. _credits];
        public IReadOnlyList<(string Reference, int CustomerId, decimal Amount)> Debits => [.. _debits];
        public void Reset() { _credits.Clear(); _debits.Clear(); }

        public Task<LedgerResult> HoldAsync(string reference, LedgerCustomer customer, decimal amount, string? description, CancellationToken ct) => Task.FromResult(LedgerResult.Ok);
        public Task<LedgerResult> SettleAsync(string reference, decimal netAmount, CancellationToken ct) => Task.FromResult(LedgerResult.Ok);
        public Task<LedgerResult> ReleaseAsync(string reference, CancellationToken ct) => Task.FromResult(LedgerResult.Ok);
        public Task<LedgerResult> DebitAsync(string reference, LedgerCustomer customer, decimal amount, LedgerEntryType type, string? description, CancellationToken ct)
        {
            _debits.Enqueue((reference, customer.Id!.Value, amount));
            return Task.FromResult(LedgerResult.Ok);
        }
        public Task<LedgerResult> CreditAsync(string reference, LedgerCustomer customer, decimal amount, LedgerEntryType type, string? description, CancellationToken ct)
        {
            _credits.Enqueue((reference, customer.Id!.Value, amount));
            return Task.FromResult(LedgerResult.Ok);
        }
    }

    /// <summary>
    /// Mints a JWT signed with the same shared dev key/issuer/audience the service validates
    /// against (see appsettings.json "Jwt" section), matching the claim shape auth-service's
    /// TokenService issues, plus the "customerId"/"agentId" claims TicketsController requires.
    /// </summary>
    /// <summary>A token shaped like auth-service's, carrying the permissions it gives the role.</summary>
    public string GenerateTestJwt(string userType = "Customer", string role = "CustomerWeb")
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(TestSigningKey));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, "1"),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new("login_name", "testcustomer"),
            new("user_type", userType),
            new("domain_id", "1"),
            new(ClaimTypes.Role, role),
        };
        claims.AddRange(AuthServiceRolePermissions.For([role]).Select(p => new Claim("permission", p)));

        var token = new JwtSecurityToken(
            issuer: "cog-auth-service",
            audience: "cog-services",
            claims: claims,
            notBefore: DateTime.UtcNow,
            expires: DateTime.UtcNow.AddHours(1),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public async Task ResetDatabaseAsync()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LotteryDbContext>();
        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync(); // runs seed: Pick3 (Id=1) + Pick4 (Id=2)
        Ledger.Reset();
    }

    /// <summary>Applies or rolls back the migrations up to <paramref name="migrationId"/>.</summary>
    public async Task MigrateToAsync(string migrationId)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LotteryDbContext>();
        await Microsoft.EntityFrameworkCore.Infrastructure.AccessorExtensions.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>(db).MigrateAsync(migrationId);
    }

    /// <summary>Moves a drawing an hour into the past (tickets are bought while it is open, graded after).</summary>
    public async Task MoveDrawingToThePastAsync(long drawingId)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LotteryDbContext>();
        await db.DrawingDetails.Where(d => d.Id == drawingId)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.DrawingDate, DateTime.UtcNow.AddHours(-1)));
    }

    /// <summary>A seeded drawing and the date a ticket for it must name (its UTC day).</summary>
    public sealed record SeededDrawing(long Id, DateTime PlayDate);

    /// <summary>
    /// Seeds a drawing at now + <paramref name="fromNow"/> (default: 4 hours when open, 1 hour ago
    /// when not), with a 60-minute sales cutoff.
    /// </summary>
    public async Task<SeededDrawing> SeedDrawingAsync(LotteryGameType gameType, bool isOpen = true, TimeSpan? fromNow = null)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LotteryDbContext>();
        var gameId = gameType == LotteryGameType.Pick3 ? 1 : 2;
        var n = Interlocked.Increment(ref _drawingSeed);
        var now = DateTime.UtcNow;
        var drawing = new DrawingDetail
        {
            LotteryGameId = gameId,
            Name = $"{gameType} Drawing {n}",
            // Purchasing requires DrawingDate > now (see LotteryGameService.PurchaseTicketAsync)
            DrawingDate = now + (fromNow ?? (isOpen ? TimeSpan.FromHours(4) : TimeSpan.FromHours(-1))),
            TimeZoneId = "UTC",
            MinutesToDraw = 60,
            IsActive = true
        };
        db.DrawingDetails.Add(drawing);
        await db.SaveChangesAsync();
        return new SeededDrawing(drawing.Id, drawing.DrawingDate.Date);
    }
}
