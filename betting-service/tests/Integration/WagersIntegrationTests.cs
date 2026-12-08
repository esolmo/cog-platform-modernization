using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using BettingService.Data;
using BettingService.Entities;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.IdentityModel.Tokens;
using Testcontainers.MsSql;
using Testcontainers.Redis;
using Xunit;

namespace BettingService.Tests.Integration;

[Collection("Betting Integration")]
public class WagersIntegrationTests : IAsyncLifetime
{
    private readonly BettingApiFactory _factory;
    private HttpClient _client = null!;

    public WagersIntegrationTests(BettingApiFactory factory)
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

    // ── GET /api/wagers ──────────────────────────────────────────────────────────

    [Fact]
    public async Task GetWagers_ForKnownCustomer_ReturnsOk()
    {
        await _factory.SeedCustomerAsync(6);

        var response = await _client.GetAsync("/api/wagers?customerId=6");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GetWagers_TakesAStatusInAnyCase_AndAPeriodWithAnOffset()
    {
        await _factory.SeedCustomerAsync(6);

        var settled = await _client.GetAsync("/api/wagers?customerId=6&status=settled&from=2026-12-07T00:00:00Z&to=2026-12-14T00:00:00Z&pageSize=200");
        var open = await _client.GetAsync("/api/wagers?customerId=6&status=Open&from=2026-12-06T19:00:00-05:00");

        settled.StatusCode.Should().Be(HttpStatusCode.OK);
        open.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("status=closed")]
    [InlineData("from=yesterday")]
    [InlineData("from=2026-12-14T00:00:00Z&to=2026-12-07T00:00:00Z")]
    public async Task GetWagers_WithAStatusOrPeriodItCannotUse_Returns400(string query)
    {
        await _factory.SeedCustomerAsync(6);

        var response = await _client.GetAsync($"/api/wagers?customerId=6&{query}");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task GetWagers_GivesTheTimeAWagerWasPlacedInUtc()
    {
        var (_, periodId) = await _factory.SeedGameAsync();
        await _factory.SeedCustomerAsync(1);
        (await _client.PostAsJsonAsync("/api/wagers", new
        {
            CustomerId = 1, WagerType = 1, RiskAmount = 110m,
            Items = new[] { new { GamePeriodId = periodId, ItemType = 1, Side = 1 } }
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // Read back from SQL Server, which keeps no kind: the JSON must still say it is UTC.
        var json = await _client.GetStringAsync("/api/wagers?customerId=1&status=open");

        json.Should().MatchRegex("\"createdAt\":\"[0-9T:.-]+Z\"");
    }

    [Fact]
    public async Task GetWagers_ForUnknownCustomer_Returns404()
    {
        var response = await _client.GetAsync("/api/wagers?customerId=987654");
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // ── POST /api/wagers ─────────────────────────────────────────────────────────

    [Fact]
    public async Task CreateWager_ValidStraightBet_Returns201()
    {
        var (gameId, periodId) = await _factory.SeedGameAsync();
        await _factory.SeedCustomerAsync(1);

        var response = await _client.PostAsJsonAsync("/api/wagers", new
        {
            CustomerId = 1,
            WagerType = 1, // Straight
            RiskAmount = 110m,
            Items = new[]
            {
                new { GamePeriodId = periodId, ItemType = 1, Side = 1 } // Spread, Home
            }
        });

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await response.Content.ReadFromJsonAsync<WagerResponse>();
        body!.RiskAmount.Should().Be(110m);
        body.Status.Should().Be("Pending");
    }

    [Fact]
    public async Task CreateWager_IdempotentKey_ReturnsSameWager()
    {
        var (_, periodId) = await _factory.SeedGameAsync();
        await _factory.SeedCustomerAsync(2);

        var idempotencyKey = Guid.NewGuid().ToString();
        var request = new
        {
            CustomerId = 2,
            WagerType = 1,
            RiskAmount = 55m,
            IdempotencyKey = idempotencyKey,
            Items = new[] { new { GamePeriodId = periodId, ItemType = 1, Side = 1 } }
        };

        var first = await _client.PostAsJsonAsync("/api/wagers", request);
        var second = await _client.PostAsJsonAsync("/api/wagers", request);

        first.StatusCode.Should().Be(HttpStatusCode.Created);
        second.StatusCode.Should().Be(HttpStatusCode.Created);
        var w1 = await first.Content.ReadFromJsonAsync<WagerResponse>();
        var w2 = await second.Content.ReadFromJsonAsync<WagerResponse>();
        w1!.Id.Should().Be(w2!.Id);
    }

    [Fact]
    public async Task CreateWager_MissingItems_Returns400()
    {
        var response = await _client.PostAsJsonAsync("/api/wagers", new
        {
            CustomerId = 1,
            WagerType = 1,
            RiskAmount = 100m,
            Items = Array.Empty<object>()
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task CreateWager_SameIdempotencyKeyConcurrently_CreatesOneWager()
    {
        var (_, periodId) = await _factory.SeedGameAsync();
        await _factory.SeedCustomerAsync(4);
        var key = Guid.NewGuid().ToString();
        var token = _factory.GenerateTestJwt();

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(async _ =>
        {
            using var client = _factory.CreateClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return await client.PostAsJsonAsync("/api/wagers", new
            {
                CustomerId = 4, WagerType = 1, RiskAmount = 20m, IdempotencyKey = key,
                Items = new[] { new { GamePeriodId = periodId, ItemType = 1, Side = 1 } }
            });
        }));

        responses.Should().OnlyContain(r => r.StatusCode == HttpStatusCode.Created, "a lost race must not surface as 500");
        var ids = await Task.WhenAll(responses.Select(async r => (await r.Content.ReadFromJsonAsync<WagerResponse>())!.Id));
        ids.Distinct().Should().ContainSingle();
    }

    [Fact]
    public async Task CreateWager_TeaserWithoutATeaser_Returns400()
    {
        var (_, periodId) = await _factory.SeedGameAsync();
        await _factory.SeedCustomerAsync(5);

        var response = await _client.PostAsJsonAsync("/api/wagers", new
        {
            CustomerId = 5, WagerType = 3, RiskAmount = 20m,
            Items = new[] { new { GamePeriodId = periodId, ItemType = 1, Side = 1 } }
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // ── Teasers and if-bets ──────────────────────────────────────────────────────

    private async Task<int> CreateSixPointTeaserAsync()
    {
        var sports = await _client.GetFromJsonAsync<List<IdOnly>>("/api/games/sports");
        var response = await _client.PostAsJsonAsync("/api/teasers", new
        {
            Name = "6pt", Ties = "Push", MinPicks = 2, MaxPicks = 2,
            SportRules = new[] { new { SportTypeId = sports![0].Id, ItemType = "Spread", Points = 6m } },
            PayCard = new[] { new { LegsPicked = 2, LegsWon = 2, Price = -110m } }
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<IdOnly>())!.Id;
    }

    [Fact]
    public async Task Teaser_SetUp_Placed_AndGraded_OverHttp()
    {
        var (game1, period1) = await _factory.SeedGameAsync();   // spread −3
        var (game2, period2) = await _factory.SeedGameAsync();
        await _factory.SeedCustomerAsync(7);
        var teaserId = await CreateSixPointTeaserAsync();

        var placed = await _client.PostAsJsonAsync("/api/wagers", new
        {
            CustomerId = 7, WagerType = "Teaser", TeaserId = teaserId, RiskAmount = 110m,
            Items = new[]
            {
                new { GamePeriodId = period1, ItemType = "Spread", Side = "Home" },   // −3 teased to +3
                new { GamePeriodId = period2, ItemType = "Spread", Side = "Away" }    // +3 teased to +9 (home −9)
            }
        });
        placed.StatusCode.Should().Be(HttpStatusCode.Created, await placed.Content.ReadAsStringAsync());
        var wager = (await placed.Content.ReadFromJsonAsync<TeaserWagerResponse>())!;
        wager.WinAmount.Should().Be(100m);
        wager.Teaser!.Name.Should().Be("6pt");
        wager.Items.OrderBy(i => i.LegNumber).Select(i => i.PointsAtTimeOfWager).Should().Equal(3m, -9m);

        // Home loses game 1 by 2 (covers +3); home wins game 2 by 8 (away +9 covers).
        (await _client.PostAsJsonAsync($"/api/games/{game1}/grade",
            new { PeriodScores = new[] { new { PeriodId = period1, HomeScore = 18, AwayScore = 20 } } })).EnsureSuccessStatusCode();
        (await _client.PostAsJsonAsync($"/api/games/{game2}/grade",
            new { PeriodScores = new[] { new { PeriodId = period2, HomeScore = 28, AwayScore = 20 } } })).EnsureSuccessStatusCode();

        var graded = await _client.GetFromJsonAsync<TeaserWagerResponse>($"/api/wagers/{wager.Id}");
        graded!.Status.Should().Be("Won");
        graded.ActualPayout.Should().Be(210m);
    }

    [Fact]
    public async Task LinesManager_CreatesModifiesAndGradesGames_OtherStaffCannot()
    {
        using var lines = _factory.CreateClient();
        lines.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", _factory.GenerateStaffJwt("linesmgr1", "LinesManager"));
        using var writer = _factory.CreateClient();
        writer.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", _factory.GenerateStaffJwt("betmaker1", "TicketWriter"));
        var (seededGame, _) = await _factory.SeedGameAsync();
        var seeded = await _client.GetFromJsonAsync<GameBody>($"/api/games/{seededGame}");
        var newGame = new
        {
            SportTypeId = seeded!.SportTypeId, HomeTeam = "Bills", AwayTeam = "Chiefs",
            GameDate = DateTime.UtcNow.AddDays(2), RotationNumber = "901",
            Periods = new[] { new { PeriodDescription = "Game", PeriodNumber = 0 } }
        };

        (await writer.PostAsJsonAsync("/api/games", newGame)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var created = await lines.PostAsJsonAsync("/api/games", newGame);
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var game = (await created.Content.ReadFromJsonAsync<GameBody>())!;

        var modified = await lines.PutAsJsonAsync($"/api/games/{game.Id}", new
        {
            HomeTeam = "Bills", AwayTeam = "Chiefs", GameDate = DateTime.UtcNow.AddDays(3), RotationNumber = "903"
        });
        modified.StatusCode.Should().Be(HttpStatusCode.OK, await modified.Content.ReadAsStringAsync());
        (await lines.PutAsJsonAsync($"/api/lines/{game.Periods[0].Id}/spread", new { Spread = -2.5m, Juice = -110m }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var score = new { PeriodScores = new[] { new { PeriodId = game.Periods[0].Id, HomeScore = 24, AwayScore = 17 } } };
        (await writer.PostAsJsonAsync($"/api/games/{game.Id}/grade", score)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var graded = await lines.PostAsJsonAsync($"/api/games/{game.Id}/grade", score);
        graded.StatusCode.Should().Be(HttpStatusCode.OK, await graded.Content.ReadAsStringAsync());
        (await _client.GetFromJsonAsync<GameBody>($"/api/games/{game.Id}"))!.Status.Should().Be("Final");
    }

    [Fact]
    public async Task LinesMaker_SetsLinesAndShades_ButNeitherSetsUpNorGradesGames()
    {
        HttpClient Staff(string login, string role)
        {
            var client = _factory.CreateClient();
            client.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", _factory.GenerateStaffJwt(login, role));
            return client;
        }
        using var maker = Staff("linesmaker1", "LinesMaker");
        using var readOnly = Staff("readonly1", "ReadOnly");
        using var superAdmin = Staff("superadmin1", "SuperAdmin");
        var (gameId, periodId) = await _factory.SeedGameAsync();
        var seeded = await _client.GetFromJsonAsync<GameBody>($"/api/games/{gameId}");

        (await maker.PutAsJsonAsync($"/api/lines/{periodId}/spread", new { Spread = -4m, Juice = -110m }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await maker.PutAsJsonAsync($"/api/lines/{periodId}/moneyline", new { HomeMoneyLine = -170m, AwayMoneyLine = 150m }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await maker.PostAsJsonAsync($"/api/lines/{periodId}/shade", new { AgentId = BettingApiFactory.BaseAgentId, SpreadAdjustment = -0.5m }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await maker.PostAsJsonAsync("/api/games", new
        {
            SportTypeId = seeded!.SportTypeId, HomeTeam = "Jets", AwayTeam = "Giants",
            GameDate = DateTime.UtcNow.AddDays(2), Periods = new[] { new { PeriodDescription = "Game", PeriodNumber = 0 } }
        })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var score = new { PeriodScores = new[] { new { PeriodId = periodId, HomeScore = 21, AwayScore = 14 } } };
        (await maker.PostAsJsonAsync($"/api/games/{gameId}/grade", score)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // ReadOnly sees an agent's offered lines and changes none; SuperAdmin grades (Wagers.Grade).
        (await readOnly.GetAsync($"/api/lines/{periodId}?agentId={BettingApiFactory.BaseAgentId}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await readOnly.PutAsJsonAsync($"/api/lines/{periodId}/spread", new { Spread = -1m, Juice = -110m }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await readOnly.PostAsJsonAsync($"/api/lines/{periodId}/shade", new { AgentId = BettingApiFactory.BaseAgentId, SpreadAdjustment = 1m }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var graded = await superAdmin.PostAsJsonAsync($"/api/games/{gameId}/grade", score);
        graded.StatusCode.Should().Be(HttpStatusCode.OK, await graded.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Lines_OnAMissingPeriod_Are404_AndMeaninglessPricesAre400()
    {
        // _client is Admin. A missing period used to fail on the GamePeriods foreign key (500).
        (await _client.PutAsJsonAsync("/api/lines/999999/spread", new { Spread = -1.5m, Juice = -110m }))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await _client.PutAsJsonAsync("/api/lines/999999/moneyline", new { HomeMoneyLine = -120m, AwayMoneyLine = 100m }))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await _client.PutAsJsonAsync("/api/lines/999999/total", new { Total = 44.5m, OverJuice = -110m, UnderJuice = -110m }))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

        var (_, periodId) = await _factory.SeedGameAsync();
        (await _client.PutAsJsonAsync($"/api/lines/{periodId}/moneyline", new { }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await _client.PutAsJsonAsync($"/api/lines/{periodId}/spread", new { Spread = -1.3m, Juice = -110m }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await _client.PutAsJsonAsync($"/api/lines/{periodId}/total", new { Total = 0m }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        // A pick'em spread is a real line.
        (await _client.PutAsJsonAsync($"/api/lines/{periodId}/spread", new { Spread = 0m, Juice = -110m }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("Final")]
    [InlineData("Cancelled")]
    [InlineData("Postponed")]
    public async Task Lines_OnAClosedGame_Are409_AndUnchanged(string status)
    {
        var (gameId, periodId) = await _factory.SeedGameAsync();
        (await _client.PutAsJsonAsync($"/api/lines/{periodId}/spread", new { Spread = -3.5m, Juice = -110m }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await _client.PatchAsJsonAsync($"/api/games/{gameId}/status", new { Status = status }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // _client is Admin: even it cannot move the lines of a game that is over.
        var spread = await _client.PutAsJsonAsync($"/api/lines/{periodId}/spread", new { Spread = 7.5m, Juice = -110m });
        spread.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await spread.Content.ReadAsStringAsync()).Should().Contain("INVALID_STATE");
        (await _client.PutAsJsonAsync($"/api/lines/{periodId}/moneyline", new { HomeMoneyLine = -150m, AwayMoneyLine = 130m }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await _client.PutAsJsonAsync($"/api/lines/{periodId}/total", new { Total = 44.5m, OverJuice = -110m, UnderJuice = -110m }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await _client.PostAsJsonAsync($"/api/lines/{periodId}/shade", new { AgentId = BettingApiFactory.BaseAgentId, SpreadAdjustment = 0.5m }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);

        var lines = await _client.GetFromJsonAsync<LinesBody>($"/api/lines/{periodId}");
        lines!.Spread.Should().Be(-3.5m);
    }

    [Fact]
    public async Task Lines_OnALiveGame_StillMove()
    {
        var (gameId, periodId) = await _factory.SeedGameAsync();
        (await _client.PatchAsJsonAsync($"/api/games/{gameId}/status", new { Status = "InProgress" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        (await _client.PutAsJsonAsync($"/api/lines/{periodId}/spread", new { Spread = -1.5m, Juice = -110m }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GameEdits_OnAFinalGame_Are409ProblemDetails_WithInvalidState()
    {
        var (gameId, _) = await _factory.SeedGameAsync();
        (await _client.PatchAsJsonAsync($"/api/games/{gameId}/status", new { Status = "Final" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var response = await _client.PostAsJsonAsync($"/api/games/{gameId}/periods", new { PeriodDescription = "2nd Half", PeriodNumber = 2 });

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var problem = await response.Content.ReadFromJsonAsync<ProblemBody>();
        problem!.Detail.Should().Be("INVALID_STATE");
        problem.Title.Should().Contain("Final or Cancelled");
        (await _client.GetAsync("/api/games/999999")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private record ProblemBody(string? Title, string? Detail);

    private record LinesBody(decimal? Spread);

    private record GameBody(int Id, int SportTypeId, string Status, List<PeriodBody> Periods);
    private record PeriodBody(int Id);

    [Fact]
    public async Task Teasers_CanBeSetUpOnlyByLinesManagersAndAdmins()
    {
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", _factory.GenerateAgentJwt("agent1", BettingApiFactory.BaseAgentId));

        (await _client.PostAsJsonAsync("/api/teasers", new { Name = "x" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await _client.GetAsync("/api/teasers")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _client.GetAsync("/api/teasers?includeSuspended=true")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task CustomerTeasers_AreSetByTheCustomersAgent_SeenByTheCustomer_AndLimitWhatItPlaces()
    {
        var (_, period1) = await _factory.SeedGameAsync();
        var (_, period2) = await _factory.SeedGameAsync();
        await _factory.SeedCustomerAsync(7);
        var teaserId = await CreateSixPointTeaserAsync();
        var placeTeaser = new
        {
            CustomerId = 7, WagerType = "Teaser", TeaserId = teaserId, RiskAmount = 110m,
            Items = new[]
            {
                new { GamePeriodId = period1, ItemType = "Spread", Side = "Home" },
                new { GamePeriodId = period2, ItemType = "Spread", Side = "Away" }
            }
        };

        using var agent = _factory.CreateClient();
        agent.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", _factory.GenerateAgentJwt("agent1", BettingApiFactory.BaseAgentId));
        var emptied = await agent.PutAsJsonAsync("/api/customers/7/teasers", new { TeaserIds = Array.Empty<int>() });
        emptied.StatusCode.Should().Be(HttpStatusCode.OK, await emptied.Content.ReadAsStringAsync());

        using var customer = _factory.CreateClient();
        customer.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", _factory.GenerateCustomerJwt("cust7", 7));
        var seen = await customer.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/customers/7/teasers");
        seen.GetProperty("hasOwnList").GetBoolean().Should().BeTrue();
        seen.GetProperty("offered").GetArrayLength().Should().Be(0);
        (await customer.PutAsJsonAsync("/api/customers/7/teasers", new { TeaserIds = new[] { teaserId } }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await customer.DeleteAsync("/api/customers/7/teasers")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var refused = await _client.PostAsJsonAsync("/api/wagers", placeTeaser);
        refused.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await refused.Content.ReadAsStringAsync()).Should().Contain("TEASER_NOT_OFFERED");

        (await agent.DeleteAsync("/api/customers/7/teasers")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _client.PostAsJsonAsync("/api/wagers", placeTeaser)).StatusCode.Should().Be(HttpStatusCode.Created);

        (await agent.PutAsJsonAsync("/api/customers/7/teasers", new { TeaserIds = new[] { teaserId, teaserId } }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await agent.PutAsJsonAsync("/api/customers/7/teasers", new { TeaserIds = new[] { 999_999 } }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await agent.PutAsJsonAsync($"/api/teasers/{teaserId}/base-offering", new { BaseOffering = false }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task IfBet_IsPlacedWithEachLegsAmounts()
    {
        var (_, period1) = await _factory.SeedGameAsync();
        var (_, period2) = await _factory.SeedGameAsync();
        await _factory.SeedCustomerAsync(8);

        var placed = await _client.PostAsJsonAsync("/api/wagers", new
        {
            CustomerId = 8, WagerType = "IfBet", RiskAmount = 110m, ContinueOnPush = true,
            Items = new[]
            {
                new { GamePeriodId = period1, ItemType = "MoneyLine", Side = "Away" },   // +130
                new { GamePeriodId = period2, ItemType = "Spread", Side = "Home" }       // −110
            }
        });

        placed.StatusCode.Should().Be(HttpStatusCode.Created, await placed.Content.ReadAsStringAsync());
        var wager = (await placed.Content.ReadFromJsonAsync<TeaserWagerResponse>())!;
        wager.WinAmount.Should().Be(243m);
        wager.ContinueOnPush.Should().BeTrue();
        wager.Items.OrderBy(i => i.LegNumber).Select(i => i.WinAmount).Should().Equal(143m, 100m);
    }

    // ── Ticket writers (legacy BetMaker) ─────────────────────────────────────────

    [Fact]
    public async Task TicketWriter_OpensAnyCustomerByLogin_AndPostsItsWager_ButCannotCancelIt()
    {
        var (_, periodId) = await _factory.SeedGameAsync();
        _factory.Directory.AddAgent(77);
        await _factory.SeedCustomerAsync(31, agentId: 77);
        using var writer = _factory.CreateClient();
        writer.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", _factory.GenerateStaffJwt("betmaker1", "TicketWriter"));
        using var supervisor = _factory.CreateClient();
        supervisor.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", _factory.GenerateStaffJwt("supervisor1", "Supervisor"));

        var opened = await writer.GetFromJsonAsync<CustomerBody>("/api/customers/lookup?login=cust31");
        opened.Should().Be(new CustomerBody(31, "cust31", 77, true));
        // A supervisor reviews any customer (Wagers.Read) but posts no wager for it.
        (await supervisor.GetAsync("/api/customers/lookup?login=cust31")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await writer.GetAsync("/api/customers/lookup?login=")).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var wager = new { CustomerId = 31, WagerType = 1, RiskAmount = 110m, Items = new[] { new { GamePeriodId = periodId, ItemType = 1, Side = 1 } } };
        (await supervisor.PostAsJsonAsync("/api/wagers", wager)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var placed = await writer.PostAsJsonAsync("/api/wagers", wager);
        placed.StatusCode.Should().Be(HttpStatusCode.Created, await placed.Content.ReadAsStringAsync());
        var body = (await placed.Content.ReadFromJsonAsync<PlacedWagerBody>())!;
        body.PlacedBy.Should().Be("betmaker1");
        body.CustomerId.Should().Be(31);

        (await writer.DeleteAsync($"/api/wagers/{body.Id}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await writer.GetFromJsonAsync<PlacedWagerBody>($"/api/wagers/{body.Id}"))!.PlacedBy.Should().Be("betmaker1");
    }

    private record CustomerBody(int Id, string LoginName, int AgentId, bool CanWager);
    private record PlacedWagerBody(int Id, int CustomerId, string? PlacedBy);

    // ── DELETE /api/wagers/{id} ──────────────────────────────────────────────────

    [Fact]
    public async Task CancelWager_ExistingPendingWager_ReturnsNoContent()
    {
        var (_, periodId) = await _factory.SeedGameAsync();
        await _factory.SeedCustomerAsync(3);

        var createResp = await _client.PostAsJsonAsync("/api/wagers", new
        {
            CustomerId = 3,
            WagerType = 1,
            RiskAmount = 100m,
            Items = new[] { new { GamePeriodId = periodId, ItemType = 2, Side = 2 } }
        });
        var created = await createResp.Content.ReadFromJsonAsync<WagerResponse>();

        var cancel = await _client.DeleteAsync($"/api/wagers/{created!.Id}");
        cancel.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    // ── Agent line shades ────────────────────────────────────────────────────────

    [Fact]
    public async Task Shade_IsInheritedBySubAgentsWithoutTheirOwn()
    {
        var (_, periodId) = await _factory.SeedGameAsync();   // home ML −150
        const int subAgent = BettingApiFactory.BaseAgentId + 100;
        _factory.Directory.AddAgent(subAgent, parentAgentId: BettingApiFactory.BaseAgentId);
        await _factory.SeedCustomerAsync(8, agentId: subAgent);

        (await _client.PostAsJsonAsync($"/api/lines/{periodId}/shade", new
        {
            AgentId = BettingApiFactory.BaseAgentId, HomeMoneyLineAdjustment = -10m
        })).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var offered = await _client.GetFromJsonAsync<System.Text.Json.JsonElement>($"/api/lines/{periodId}?agentId={subAgent}");
        offered.GetProperty("homeMoneyLine").GetDecimal().Should().Be(-160m);

        var quote = await _client.PostAsJsonAsync("/api/wagers/quote", new
        {
            CustomerId = 8, WagerType = 1, RiskAmount = 160m,
            Items = new[] { new { GamePeriodId = periodId, ItemType = 2, Side = 1 } }
        });
        quote.StatusCode.Should().Be(HttpStatusCode.OK, await quote.Content.ReadAsStringAsync());
        (await quote.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>())
            .GetProperty("items")[0].GetProperty("lineAtTimeOfWager").GetDecimal().Should().Be(-160m);

        _factory.Directory.Available = false;
        (await _client.GetAsync($"/api/lines/{periodId}?agentId={subAgent}")).StatusCode
            .Should().Be(HttpStatusCode.ServiceUnavailable);
        _factory.Directory.Available = true;
    }

    [Fact]
    public async Task Shade_PricesItsAgentsCustomers_AndTheLinesEndpointShowsItToLinesManagers()
    {
        var (_, periodId) = await _factory.SeedGameAsync();   // home −3, ML −150/+130
        await _factory.SeedCustomerAsync(1);                   // agent BaseAgentId

        var shade = await _client.PostAsJsonAsync($"/api/lines/{periodId}/shade", new
        {
            AgentId = BettingApiFactory.BaseAgentId, SpreadAdjustment = -0.5m, HomeMoneyLineAdjustment = -10m
        });
        shade.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var offered = await _client.GetFromJsonAsync<System.Text.Json.JsonElement>(
            $"/api/lines/{periodId}?agentId={BettingApiFactory.BaseAgentId}");
        offered.GetProperty("spread").GetDecimal().Should().Be(-3.5m);
        offered.GetProperty("homeMoneyLine").GetDecimal().Should().Be(-160m);
        var posted = await _client.GetFromJsonAsync<System.Text.Json.JsonElement>($"/api/lines/{periodId}");
        posted.GetProperty("homeMoneyLine").GetDecimal().Should().Be(-150m);

        var request = new
        {
            CustomerId = 1, WagerType = 1, RiskAmount = 160m,
            Items = new[] { new { GamePeriodId = periodId, ItemType = 2, Side = 1 } } // MoneyLine, Home
        };
        var quote = await _client.PostAsJsonAsync("/api/wagers/quote", request);
        quote.StatusCode.Should().Be(HttpStatusCode.OK);
        var quoted = await quote.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        quoted.GetProperty("winAmount").GetDecimal().Should().Be(100m);
        quoted.GetProperty("items")[0].GetProperty("lineAtTimeOfWager").GetDecimal().Should().Be(-160m);

        var wager = await _client.PostAsJsonAsync("/api/wagers", request);
        wager.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await wager.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        body.GetProperty("winAmount").GetDecimal().Should().Be(100m);
        body.GetProperty("items")[0].GetProperty("lineAtTimeOfWager").GetDecimal().Should().Be(-160m);
    }

    [Fact]
    public async Task LinesForAnAgent_AreShownToThatAgent_NotToOthers()
    {
        var (_, periodId) = await _factory.SeedGameAsync();
        _factory.Directory.AddAgent(88);
        using var agent = _factory.CreateClient();
        agent.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", _factory.GenerateAgentJwt("agent1", BettingApiFactory.BaseAgentId));
        using var customer = _factory.CreateClient();
        customer.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", _factory.GenerateCustomerJwt("cust1", 1));

        (await agent.GetAsync($"/api/lines/{periodId}?agentId={BettingApiFactory.BaseAgentId}")).StatusCode
            .Should().Be(HttpStatusCode.OK);
        (await agent.GetAsync($"/api/lines/{periodId}?agentId=88")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await customer.GetAsync($"/api/lines/{periodId}?agentId={BettingApiFactory.BaseAgentId}")).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);
        (await agent.GetAsync($"/api/lines/{periodId}")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Agents_ShadeTheirOwnAndTheirSubAgentsLines_SubAgentsAndOthersCannot()
    {
        var (_, periodId) = await _factory.SeedGameAsync();   // home −3, ML −150/+130
        const int master = BettingApiFactory.BaseAgentId, sub = 61, other = 62;
        _factory.Directory.AddAgent(sub, parentAgentId: master).AddAgent(other);
        using var masterClient = _factory.CreateClient();
        masterClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", _factory.GenerateAgentJwt("demomaster", master, "MasterAgent"));
        using var subClient = _factory.CreateClient();
        subClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", _factory.GenerateAgentJwt("demosub1", sub, "SubAgent"));
        using var writer = _factory.CreateClient();
        writer.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", _factory.GenerateStaffJwt("betmaker1", "TicketWriter"));

        var own = await masterClient.PostAsJsonAsync($"/api/lines/{periodId}/shade", new { AgentId = master, SpreadAdjustment = -0.5m });
        own.StatusCode.Should().Be(HttpStatusCode.NoContent, await own.Content.ReadAsStringAsync());
        (await masterClient.PostAsJsonAsync($"/api/lines/{periodId}/shade", new { AgentId = sub, HomeMoneyLineAdjustment = -10m }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await masterClient.PostAsJsonAsync($"/api/lines/{periodId}/shade", new { AgentId = other, SpreadAdjustment = -0.5m }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await subClient.PostAsJsonAsync($"/api/lines/{periodId}/shade", new { AgentId = sub, SpreadAdjustment = 1m }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await writer.PostAsJsonAsync($"/api/lines/{periodId}/shade", new { AgentId = master, SpreadAdjustment = 1m }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var shade = await masterClient.GetFromJsonAsync<System.Text.Json.JsonElement>($"/api/lines/{periodId}/shade/{sub}");
        shade.GetProperty("homeMoneyLineAdjustment").GetDecimal().Should().Be(-10m);
        var offeredToSub = await subClient.GetFromJsonAsync<System.Text.Json.JsonElement>($"/api/lines/{periodId}?agentId={sub}");
        offeredToSub.GetProperty("homeMoneyLine").GetDecimal().Should().Be(-160m);
        offeredToSub.GetProperty("spread").GetDecimal().Should().Be(-3m, "the sub-agent's own shade applies whole");

        (await subClient.DeleteAsync($"/api/lines/{periodId}/shade/{sub}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await masterClient.DeleteAsync($"/api/lines/{periodId}/shade/{sub}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await masterClient.GetAsync($"/api/lines/{periodId}/shade/{sub}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var inherited = await subClient.GetFromJsonAsync<System.Text.Json.JsonElement>($"/api/lines/{periodId}?agentId={sub}");
        inherited.GetProperty("spread").GetDecimal().Should().Be(-3.5m, "without its own, the sub-agent gets its master's shade");
    }

    [Fact]
    public async Task Shade_NotInHalfPoints_Returns400()
    {
        var (_, periodId) = await _factory.SeedGameAsync();

        var response = await _client.PostAsJsonAsync($"/api/lines/{periodId}/shade", new
        {
            AgentId = BettingApiFactory.BaseAgentId, SpreadAdjustment = -0.25m
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // ── GET /api/games ───────────────────────────────────────────────────────────

    [Fact]
    public async Task GetGames_ReturnsOk()
    {
        await _factory.SeedGameAsync();
        var response = await _client.GetAsync("/api/games");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // ── /health ──────────────────────────────────────────────────────────────────

    [Fact]
    public async Task HealthLive_Returns200()
    {
        var response = await _client.GetAsync("/health/live");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private record WagerResponse(int Id, decimal RiskAmount, decimal WinAmount, string Status, string WagerType);

    private record IdOnly(int Id);

    private record TeaserWagerResponse(int Id, decimal WinAmount, decimal? ActualPayout, string Status, bool ContinueOnPush,
        TeaserTermsBody? Teaser, List<LegBody> Items);

    private record TeaserTermsBody(string? Name);

    private record LegBody(int LegNumber, decimal? PointsAtTimeOfWager, decimal? WinAmount);
}

[CollectionDefinition("Betting Integration")]
public class BettingIntegrationCollection : ICollectionFixture<BettingApiFactory> { }

public class BettingApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly MsSqlContainer _sql = new MsSqlBuilder()
        .WithImage("mcr.microsoft.com/mssql/server:2022-latest")
        .WithPassword("Integration_Test_P@ss1")
        .Build();

    private readonly RedisContainer _redis = new RedisBuilder()
        .WithImage("redis:7-alpine")
        .Build();

    public const string TestSigningKey = Cog.ServiceDefaults.Security.JwtSigningKeyGuard.DevelopmentSigningKey;

    /// <summary>Thread-safe stand-in for accounts-service's ledger.</summary>
    internal ConcurrentLedger Ledger { get; } = new();

    /// <summary>Stand-in for accounts-service's directory (customers, limits, agent tree).</summary>
    internal FakeAccountsDirectory Directory { get; } = new();

    /// <summary>accounts-service id of the agent that seeded customers belong to.</summary>
    public const int BaseAgentId = 1;

    private int _gameSeed = 1;

    public async Task InitializeAsync() =>
        await Task.WhenAll(_sql.StartAsync(), _redis.StartAsync());

    public new async Task DisposeAsync() =>
        await Task.WhenAll(_sql.DisposeAsync().AsTask(), _redis.DisposeAsync().AsTask());

    private string GetTestConnectionString() => GetConnectionString("BettingServiceTest");

    /// <summary>A connection string for another database on the same SQL container.</summary>
    internal string GetConnectionString(string database) =>
        new SqlConnectionStringBuilder(_sql.GetConnectionString()) { InitialCatalog = database }.ConnectionString;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        // The signing key is no longer in appsettings.json (it comes from the environment / k8s Secret).
        builder.UseSetting("Jwt:SecretKey", TestSigningKey);
        builder.ConfigureServices(services =>
        {
            // accounts-service is not running here: use the in-memory ledger.
            services.RemoveAll<Cog.ServiceDefaults.Ledger.IAccountsLedgerClient>();
            services.AddSingleton<Cog.ServiceDefaults.Ledger.IAccountsLedgerClient>(Ledger);
            services.RemoveAll<Cog.ServiceDefaults.Directory.IAccountsDirectoryClient>();
            services.AddSingleton<Cog.ServiceDefaults.Directory.IAccountsDirectoryClient>(Directory);

            var desc = services.SingleOrDefault(d =>
                d.ServiceType == typeof(DbContextOptions<BettingDbContext>));
            if (desc != null) services.Remove(desc);

            services.AddDbContext<BettingDbContext>(o => o.UseSqlServer(GetTestConnectionString(),
                sql => sql.EnableRetryOnFailure(3)));

            services.AddSingleton<StackExchange.Redis.IConnectionMultiplexer>(_ =>
                StackExchange.Redis.ConnectionMultiplexer.Connect(_redis.GetConnectionString()));

            // The "redis" health check was registered against the fixed dev connection
            // string in appsettings, not the ephemeral test container — replace it.
            services.PostConfigure<HealthCheckServiceOptions>(options =>
            {
                foreach (var stale in options.Registrations.Where(r => r.Name == "redis").ToList())
                    options.Registrations.Remove(stale);
            });
            services.AddHealthChecks().AddRedis(_redis.GetConnectionString(), "redis");
        });
    }

    public async Task ResetDatabaseAsync()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BettingDbContext>();
        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync();
        Directory.Clear();
        Directory.AddAgent(BaseAgentId);
    }

    public async Task<(int GameId, int PeriodId)> SeedGameAsync()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BettingDbContext>();

        var gameId = Interlocked.Increment(ref _gameSeed) + 100;
        var sport = await db.SportTypes.FirstOrDefaultAsync()
                    ?? new SportType { Name = "Football", Code = "FB", DisplayOrder = 1 };
        if (sport.Id == 0) { db.SportTypes.Add(sport); await db.SaveChangesAsync(); }

        var game = new Game
        {
            Id = gameId, SportTypeId = sport.Id,
            HomeTeam = $"Home {gameId}", AwayTeam = $"Away {gameId}",
            GameDate = DateTime.UtcNow.AddDays(1), Status = GameStatus.Upcoming
        };
        db.Games.Add(game);

        var gameStrategy = db.Database.CreateExecutionStrategy();
        await gameStrategy.ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlRawAsync("SET IDENTITY_INSERT [Games] ON");
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync("SET IDENTITY_INSERT [Games] OFF");
            await transaction.CommitAsync();
        });

        var period = new GamePeriod
        { GameId = gameId, PeriodDescription = "Full Game", PeriodNumber = 0 };
        db.GamePeriods.Add(period);
        await db.SaveChangesAsync();

        db.LineSets.Add(new LineSet
        {
            GamePeriodId = period.Id, Spread = -3m, SpreadJuice = -110m,
            HomeMoneyLine = -150m, AwayMoneyLine = 130m,
            Total = 45m, OverJuice = -110m, UnderJuice = -110m,
            OfferingSpread = true, OfferingMoneyLine = true, OfferingTotal = true
        });
        await db.SaveChangesAsync();

        return (gameId, period.Id);
    }

    /// <summary>Customers live in accounts-service now: seeding means adding them to the directory.</summary>
    public Task SeedCustomerAsync(int customerId, int agentId = BaseAgentId)
    {
        Directory.AddCustomer(customerId, $"cust{customerId}", agentId);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Mints a JWT signed with the same shared dev key/issuer/audience the service validates
    /// against (see appsettings.json "Jwt" section), matching the claim shape auth-service's
    /// TokenService issues. Production auth flows are covered by auth-service integration tests.
    /// </summary>
    public string GenerateTestJwt() =>
        GenerateJwt("baseagent", "Employee", "Admin", "LinesManager");

    /// <summary>An agent token; <paramref name="agentId"/> is its accounts-service id (domain_id).</summary>
    /// <summary>A staff login (Employee) holding only <paramref name="role"/> and its auth-service permissions.</summary>
    public string GenerateStaffJwt(string loginName, string role) => GenerateJwt(loginName, "Employee", role);

    public string GenerateAgentJwt(string loginName, int agentId, string role) => GenerateJwt(loginName, "Agent", agentId, role);

    public string GenerateAgentJwt(string loginName, int agentId) => GenerateJwt(loginName, "Agent", agentId, "Agent");

    /// <summary>A customer token; <paramref name="customerId"/> is its accounts-service id (domain_id).</summary>
    public string GenerateCustomerJwt(string loginName, int customerId) =>
        GenerateJwt(loginName, "Customer", customerId, "CustomerWeb");

    private static string GenerateJwt(string loginName, string userType, params string[] roles) =>
        GenerateJwt(loginName, userType, 1, roles);

    private static string GenerateJwt(string loginName, string userType, int domainId, params string[] roles)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(TestSigningKey));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, "1"),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new("login_name", loginName),
            new("user_type", userType),
            new("domain_id", domainId.ToString()),
        };
        claims.AddRange(roles.Select(r => new Claim(ClaimTypes.Role, r)));
        claims.AddRange(AuthServiceRolePermissions.For(roles).Select(p => new Claim("permission", p)));

        var token = new JwtSecurityToken(
            issuer: "cog-auth-service",
            audience: "cog-services",
            claims: claims,
            notBefore: DateTime.UtcNow,
            expires: DateTime.UtcNow.AddHours(1),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}

/// <summary>Thread-safe in-memory ledger for integration tests (idempotent by reference).</summary>
internal sealed class ConcurrentLedger : Cog.ServiceDefaults.Ledger.IAccountsLedgerClient
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, decimal> _holds = new();
    public IReadOnlyDictionary<string, decimal> Holds => _holds;

    public Task<Cog.ServiceDefaults.Ledger.LedgerResult> HoldAsync(string reference, Cog.ServiceDefaults.Ledger.LedgerCustomer customer, decimal amount, string? description, CancellationToken ct)
    {
        _holds.TryAdd(reference, amount);
        return Task.FromResult(Cog.ServiceDefaults.Ledger.LedgerResult.Ok);
    }

    public Task<Cog.ServiceDefaults.Ledger.LedgerResult> SettleAsync(string reference, decimal netAmount, CancellationToken ct) =>
        Task.FromResult(Cog.ServiceDefaults.Ledger.LedgerResult.Ok);

    public Task<Cog.ServiceDefaults.Ledger.LedgerResult> ReleaseAsync(string reference, CancellationToken ct) =>
        Task.FromResult(Cog.ServiceDefaults.Ledger.LedgerResult.Ok);

    public Task<Cog.ServiceDefaults.Ledger.LedgerResult> DebitAsync(string reference, Cog.ServiceDefaults.Ledger.LedgerCustomer customer, decimal amount, Cog.ServiceDefaults.Ledger.LedgerEntryType type, string? description, CancellationToken ct) =>
        Task.FromResult(Cog.ServiceDefaults.Ledger.LedgerResult.Ok);

    public Task<Cog.ServiceDefaults.Ledger.LedgerResult> CreditAsync(string reference, Cog.ServiceDefaults.Ledger.LedgerCustomer customer, decimal amount, Cog.ServiceDefaults.Ledger.LedgerEntryType type, string? description, CancellationToken ct) =>
        Task.FromResult(Cog.ServiceDefaults.Ledger.LedgerResult.Ok);
}
