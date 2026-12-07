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

    private async Task<int> CountAsync(Func<AccountsDbContext, Task<int>> count)
    {
        using var scope = _factory.Services.CreateScope();
        return await count(scope.ServiceProvider.GetRequiredService<AccountsDbContext>());
    }
}
