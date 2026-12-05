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
/// Review finding #20, phase 0: accounts-service and betting-service have different agent ids,
/// so the parent must be matched by login name. A wrong parent changes which wagers an agent sees.
/// </summary>
[Collection("Betting Integration")]
public class AgentProvisioningIntegrationTests(BettingApiFactory factory) : IAsyncLifetime
{
    private HttpClient _admin = null!;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _admin = factory.CreateClient();
        _admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.GenerateTestJwt());
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private Task<HttpResponseMessage> ProvisionAgent(string login, string? parentLogin, int agentType = 2) =>
        _admin.PostAsJsonAsync("/api/internal/agents", new { loginName = login, name = login, parentLoginName = parentLogin, agentType });

    private async Task<int?> ParentIdOf(string login)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BettingDbContext>();
        return await db.Agents.Where(a => a.LoginName == login).Select(a => a.ParentAgentId).SingleAsync();
    }

    private async Task<int> IdOf(string login)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BettingDbContext>();
        return await db.Agents.Where(a => a.LoginName == login).Select(a => a.Id).SingleAsync();
    }

    [Fact]
    public async Task Provision_ResolvesParentByLoginName()
    {
        (await ProvisionAgent("m1", null, agentType: 1)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await ProvisionAgent("a1", "m1")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await ProvisionAgent("s1", "a1", agentType: 3)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await ParentIdOf("m1")).Should().BeNull();
        (await ParentIdOf("a1")).Should().Be(await IdOf("m1"));
        (await ParentIdOf("s1")).Should().Be(await IdOf("a1"));
    }

    [Fact]
    public async Task Provision_UnknownParent_Returns422AndCreatesNothing()
    {
        var response = await ProvisionAgent("orphan", "nobody");

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await response.Content.ReadAsStringAsync()).Should().Contain("PARENT_NOT_PROVISIONED");
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BettingDbContext>();
        (await db.Agents.AnyAsync(a => a.LoginName == "orphan")).Should().BeFalse();
    }

    [Fact]
    public async Task Reprovision_WithNewParent_MovesTheAgent()
    {
        await ProvisionAgent("m1", null, agentType: 1);
        await ProvisionAgent("m2", null, agentType: 1);
        await ProvisionAgent("a1", "m1");

        var response = await ProvisionAgent("a1", "m2");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await ParentIdOf("a1")).Should().Be(await IdOf("m2"));
    }

    [Fact]
    public async Task Reprovision_AsOwnParent_Returns422()
    {
        await ProvisionAgent("a1", null);

        (await ProvisionAgent("a1", "a1")).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await ParentIdOf("a1")).Should().BeNull();
    }

    [Fact]
    public async Task MasterAgent_SeesSubAgentCustomers_UnrelatedAgentDoesNot()
    {
        await ProvisionAgent("m1", null, agentType: 1);
        await ProvisionAgent("a1", "m1");
        await ProvisionAgent("s1", "a1", agentType: 3);
        await ProvisionAgent("other", null, agentType: 1);
        var customer = await _admin.PostAsJsonAsync("/api/internal/customers", new
        {
            loginName = "subcust", agentLoginName = "s1", maxStraightWager = 500m, maxParlayWager = 100m,
            maxTeaserWager = 100m, maxIfBetWager = 100m, creditLimit = 1000m
        });
        customer.StatusCode.Should().Be(HttpStatusCode.OK);
        var customerId = (await customer.Content.ReadFromJsonAsync<IdResponse>())!.Id;

        using var master = factory.CreateClient();
        master.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.GenerateAgentJwt("m1"));
        using var unrelated = factory.CreateClient();
        unrelated.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.GenerateAgentJwt("other"));

        (await master.GetAsync($"/api/wagers?customerId={customerId}"))
            .StatusCode.Should().Be(HttpStatusCode.OK, "the customer is two levels under the master agent");
        (await unrelated.GetAsync($"/api/wagers?customerId={customerId}"))
            .StatusCode.Should().NotBe(HttpStatusCode.OK, "the customer is outside the unrelated agent's tree");
    }

    private sealed record IdResponse(int Id);
}
