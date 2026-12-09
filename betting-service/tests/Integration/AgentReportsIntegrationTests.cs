using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BettingService.Data;
using BettingService.Entities;
using BettingService.Models.Responses;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BettingService.Tests.Integration;

/// <summary>The weekly figures' SQL (quarter-hour grouping and sums) on a real SQL Server.</summary>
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
}
