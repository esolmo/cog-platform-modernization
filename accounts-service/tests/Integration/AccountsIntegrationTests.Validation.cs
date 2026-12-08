using System.Net;
using System.Net.Http.Json;
using AccountsService.Data;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AccountsService.Tests.Integration;

/// <summary>Invalid create bodies are 400s and store nothing (found running the demo: an empty body created an agent).</summary>
public partial class AccountsIntegrationTests
{
    [Fact]
    public async Task CreateAgent_EmptyBody_Returns400_AndStoresNothing()
    {
        var response = await _client.PostAsJsonAsync("/api/agents", new { });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain("LoginName");
        (await CountAsync(db => db.Agents.CountAsync())).Should().Be(0);
    }

    [Fact]
    public async Task CreateAgent_LoginTooLongForTheColumn_Returns400_NotA500()
    {
        var response = await _client.PostAsJsonAsync("/api/agents", new { LoginName = "elevenchars", CreditLimitMax = 1000m });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task CreateCustomer_EmptyLogin_Returns400_AndStoresNothing()
    {
        var agentId = await _factory.SeedAgentAsync();

        var response = await _client.PostAsJsonAsync("/api/customers", new { LoginName = "", AgentId = agentId, CreditLimit = 500m });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CountAsync(db => db.Customers.CountAsync())).Should().Be(0);
    }

    [Fact]
    public async Task UpdateAgent_CommissionOver100_Returns400()
    {
        var agentId = await _factory.SeedAgentAsync();

        var response = await _client.PutAsJsonAsync($"/api/agents/{agentId}", new { CommissionRate = 500m });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task InvalidBody_FromACallerWithoutTheRight_IsStill403()
    {
        // Authorization runs before validation: a cashier learns nothing about the rules.
        using var cashier = ClientWith(_factory.GenerateStaffJwt("Cashier", "Accounts.Read", "Accounts.Deposit", "Accounts.Withdraw"));

        (await cashier.PostAsJsonAsync("/api/agents", new { })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task AwardFreePlay_NegativeAmount_Returns400_AndLeavesTheBalance()
    {
        var customerId = await _factory.SeedCustomerAsync();

        var response = await _client.PostAsJsonAsync($"/api/customers/{customerId}/free-play",
            new { Amount = -100m, Description = "take it back" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CountAsync(db => db.CustomerFreePlays.CountAsync())).Should().Be(0);
    }

    [Fact]
    public async Task AddComment_LongerThanItsColumn_Returns400_NotA500()
    {
        var customerId = await _factory.SeedCustomerAsync();

        var response = await _client.PostAsJsonAsync($"/api/customers/{customerId}/comments",
            new { Body = new string('x', 2001) });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task BatchTransactions_WithOneBadLine_Returns400_AndMovesNoMoney()
    {
        var customerId = await _factory.SeedCustomerAsync();

        var response = await _client.PostAsJsonAsync("/api/customers/batch-transactions", new
        {
            Transactions = new object[]
            {
                new { CustomerId = customerId, Type = "Credit", Amount = 50m },
                new { CustomerId = customerId, Type = "Refund", Amount = 50m },
            },
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain("Transactions[1].Type");
        (await CountAsync(db => db.CustomerTransactions.CountAsync())).Should().Be(0);
    }

    [Fact]
    public async Task Limits_CanBeReadBackAfterSaving()
    {
        // The accounts UI loads these before editing; without the GETs its form showed defaults
        // and saving overwrote the customer's real limits with them.
        var customerId = await _factory.SeedCustomerAsync();

        (await _client.PutAsJsonAsync($"/api/customers/{customerId}/wager-limits", new { MaxStraightWager = 321m }))
            .EnsureSuccessStatusCode();
        (await _client.PutAsJsonAsync($"/api/customers/{customerId}/casino-limits", new { CasinoWagerLimit = 45m }))
            .EnsureSuccessStatusCode();

        var wager  = await _client.GetFromJsonAsync<Dictionary<string, decimal>>($"/api/customers/{customerId}/wager-limits");
        var casino = await _client.GetFromJsonAsync<Dictionary<string, decimal>>($"/api/customers/{customerId}/casino-limits");

        wager!["maxStraightWager"].Should().Be(321m);
        wager["maxParlayWager"].Should().Be(200m, "the seeded value, untouched");
        casino!["casinoWagerLimit"].Should().Be(45m);
        (await _client.GetAsync("/api/customers/99999/wager-limits")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private async Task<int> CountAsync(Func<AccountsDbContext, Task<int>> count)
    {
        using var scope = _factory.Services.CreateScope();
        return await count(scope.ServiceProvider.GetRequiredService<AccountsDbContext>());
    }
}
