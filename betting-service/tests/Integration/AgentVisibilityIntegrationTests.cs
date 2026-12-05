using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BettingService.Data;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BettingService.Tests.Integration;

/// <summary>
/// Review finding #20, phase 2: betting-service stores accounts-service ids and asks
/// accounts-service's directory which agents a caller reaches. Directory tree used here:
/// master 2 → sub-agent 3 (customer 50), and an unrelated agent 9.
/// </summary>
[Collection("Betting Integration")]
public class AgentVisibilityIntegrationTests(BettingApiFactory factory) : IAsyncLifetime
{
    private const int MasterAgentId = 2;
    private const int SubAgentId = 3;
    private const int UnrelatedAgentId = 9;
    private const int CustomerId = 50;

    private HttpClient _admin = null!;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        factory.Directory
            .AddAgent(MasterAgentId)
            .AddAgent(SubAgentId, MasterAgentId)
            .AddAgent(UnrelatedAgentId)
            .AddCustomer(CustomerId, "cust50", SubAgentId);
        _admin = Client(factory.GenerateTestJwt());
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private HttpClient Client(string token)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private async Task<int> PlaceWagerAsync()
    {
        var (_, periodId) = await factory.SeedGameAsync();
        var response = await _admin.PostAsJsonAsync("/api/wagers", new
        {
            CustomerId, WagerType = 1, RiskAmount = 25m,
            Items = new[] { new { GamePeriodId = periodId, ItemType = 1, Side = 1 } }
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<IdResponse>())!.Id;
    }

    [Fact]
    public async Task Wager_StoresAccountsIds_AndLoginSnapshot()
    {
        var id = await PlaceWagerAsync();

        var wager = await _admin.GetFromJsonAsync<WagerView>($"/api/wagers/{id}");

        wager!.CustomerId.Should().Be(CustomerId);
        wager.CustomerLoginName.Should().Be("cust50");
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BettingDbContext>();
        (await db.Wagers.Where(w => w.Id == id).Select(w => w.AgentId).SingleAsync())
            .Should().Be(SubAgentId, "the wager records the customer's agent at placement");
    }

    [Theory]
    [InlineData(MasterAgentId, HttpStatusCode.OK)]
    [InlineData(SubAgentId, HttpStatusCode.OK)]
    [InlineData(UnrelatedAgentId, HttpStatusCode.NotFound)]
    public async Task Agent_SeesWagersOfItsAccountsSubtreeOnly(int agentId, HttpStatusCode expected)
    {
        var id = await PlaceWagerAsync();

        var response = await Client(factory.GenerateAgentJwt($"agent{agentId}", agentId)).GetAsync($"/api/wagers/{id}");

        response.StatusCode.Should().Be(expected);
    }

    [Fact]
    public async Task Agent_UnknownToAccounts_SeesNothing()
    {
        var id = await PlaceWagerAsync();

        var response = await Client(factory.GenerateAgentJwt("ghost", 777)).GetAsync($"/api/wagers/{id}");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task DirectoryDown_AgentRead_Returns503()
    {
        var id = await PlaceWagerAsync();
        factory.Directory.Available = false;

        var response = await Client(factory.GenerateAgentJwt("agent2", MasterAgentId)).GetAsync($"/api/wagers/{id}");

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable, "an outage must not look like a missing wager");
    }

    [Fact]
    public async Task DirectoryDown_PlacingAWager_Returns503()
    {
        var (_, periodId) = await factory.SeedGameAsync();
        factory.Directory.Available = false;
        var holdsBefore = factory.Ledger.Holds.Count;

        var response = await _admin.PostAsJsonAsync("/api/wagers", new
        {
            CustomerId, WagerType = 1, RiskAmount = 25m,
            Items = new[] { new { GamePeriodId = periodId, ItemType = 1, Side = 1 } }
        });

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        factory.Ledger.Holds.Should().HaveCount(holdsBefore, "no funds are held when the customer cannot be checked");
    }

    [Fact]
    public async Task DirectoryDown_AdminRead_StillWorks()
    {
        var id = await PlaceWagerAsync();
        factory.Directory.Available = false;

        (await _admin.GetAsync($"/api/wagers/{id}")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private sealed record IdResponse(int Id);
    private sealed record WagerView(int Id, int CustomerId, string CustomerLoginName);
}
