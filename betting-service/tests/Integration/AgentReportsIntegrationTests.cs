using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BettingService.Data;
using BettingService.Entities;
using BettingService.Models.Responses;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BettingService.Tests.Integration;

/// <summary>The agent reports' SQL (grouping and sums) on a real SQL Server.</summary>
[Collection("Betting Integration")]
public class AgentReportsIntegrationTests(BettingApiFactory factory) : IAsyncLifetime
{
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        _client = factory.CreateClient();
        await factory.ResetDatabaseAsync();
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.GenerateTestJwt());
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task WeeklyFigures_AddUpGradedBetsPerLocalDay_AndOpenBets_InSqlServer()
    {
        const int agent = BettingApiFactory.BaseAgentId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BettingDbContext>();
            Wager Bet(int customer, WagerStatus status, decimal risk, decimal? payout, DateTime? gradedUtc) => new()
            {
                CustomerId = customer, CustomerLoginName = $"cust{customer}", AgentId = agent, WagerType = WagerType.Straight,
                Status = status, RiskAmount = risk, WinAmount = risk, ActualPayout = payout, GradedAt = gradedUtc,
                CreatedAt = new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc),
            };
            db.Wagers.AddRange(
                Bet(1, WagerStatus.Won, 110m, 210m, new DateTime(2026, 12, 8, 3, 0, 0, DateTimeKind.Utc)),   // Mon 22:00 NY: +100
                Bet(1, WagerStatus.Lost, 50m, null, new DateTime(2026, 12, 8, 3, 7, 0, DateTimeKind.Utc)),   // same quarter hour: −50
                Bet(1, WagerStatus.Lost, 20m, 0m, new DateTime(2026, 12, 8, 5, 30, 0, DateTimeKind.Utc)),    // Tue 00:30 NY: −20
                Bet(2, WagerStatus.Push, 30m, null, new DateTime(2026, 12, 9, 17, 0, 0, DateTimeKind.Utc)),  // Wed: 0
                Bet(2, WagerStatus.Pending, 25m, null, null));
            await db.SaveChangesAsync();
        }

        var response = await _client.GetAsync(
            $"/api/agent-reports/weekly-figures?agentId={agent}&from=2026-12-07T00:00:00-05:00&to=2026-12-14T00:00:00-05:00&timeZone=America/New_York");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var report = (await response.Content.ReadFromJsonAsync<WeeklyFiguresResponse>())!;
        report.Players.Select(p => p.LoginName).Should().Equal("cust1", "cust2");
        report.Players[0].Days.Should().Equal(50m, -20m, 0m, 0m, 0m, 0m, 0m);
        report.Players[0].SettledCount.Should().Be(3);
        report.Players[1].SettledCount.Should().Be(1);
        report.Players[1].PendingRisk.Should().Be(25m);
        report.Total.Should().Be(30m);
    }

    [Fact]
    public async Task WeeklyFigures_RefuseAPeriodLongerThanAMonth()
    {
        var response = await _client.GetAsync("/api/agent-reports/weekly-figures?from=2026-11-01T00:00:00Z&to=2026-12-14T00:00:00Z");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Position_AddsOpenLegsPerSide_InSqlServer()
    {
        const int agent = BettingApiFactory.BaseAgentId;
        var (gameId, periodId) = await factory.SeedGameAsync();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BettingDbContext>();
            Wager Bet(WagerType type, WagerStatus status, decimal risk, decimal toWin, params (WagerItemType Market, WagerSide Side)[] legs)
            {
                var wager = new Wager
                {
                    CustomerId = 1, CustomerLoginName = "cust1", AgentId = agent, WagerType = type, Status = status,
                    RiskAmount = risk, WinAmount = toWin, CreatedAt = new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc),
                };
                foreach (var (market, side) in legs)
                    wager.Items.Add(new WagerItem { GamePeriodId = periodId, ItemType = market, Side = side, Status = WagerItemStatus.Pending });
                return wager;
            }
            db.Wagers.AddRange(
                Bet(WagerType.Straight, WagerStatus.Pending, 110m, 100m, (WagerItemType.Spread, WagerSide.Home)),
                Bet(WagerType.Straight, WagerStatus.Pending, 55m, 50m, (WagerItemType.Spread, WagerSide.Away)),
                Bet(WagerType.Parlay, WagerStatus.Pending, 10m, 26m, (WagerItemType.Spread, WagerSide.Home), (WagerItemType.Total, WagerSide.Over)),
                Bet(WagerType.Straight, WagerStatus.Lost, 99m, 90m, (WagerItemType.Spread, WagerSide.Away)));
            await db.SaveChangesAsync();
        }

        var response = await _client.GetAsync($"/api/agent-reports/position?agentId={agent}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement;
        root.GetProperty("openBets").GetInt32().Should().Be(3);
        root.GetProperty("totalRisk").GetDecimal().Should().Be(175m);
        var game = root.GetProperty("games").EnumerateArray().Single();
        game.GetProperty("gameId").GetInt32().Should().Be(gameId);
        var markets = game.GetProperty("periods").EnumerateArray().Single().GetProperty("markets").EnumerateArray().ToList();
        markets.Should().HaveCount(2);
        var spread = markets[0].GetProperty("sides").EnumerateArray().ToList();
        // Away then home: home's straight risks 110 to win 100, away's 55 to win 50.
        spread[0].GetProperty("straightRisk").GetDecimal().Should().Be(55m);
        spread[0].GetProperty("agentIfWins").GetDecimal().Should().Be(60m);
        spread[1].GetProperty("straightToWin").GetDecimal().Should().Be(100m);
        spread[1].GetProperty("agentIfWins").GetDecimal().Should().Be(-45m);
        spread[1].GetProperty("parlayLegs").GetInt32().Should().Be(1);
        markets[1].GetProperty("sides").EnumerateArray().First().GetProperty("parlayLegs").GetInt32().Should().Be(1);
    }
}
