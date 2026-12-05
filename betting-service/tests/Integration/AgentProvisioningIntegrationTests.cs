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
/// Review finding #20, phase 0: provisioning resolves an agent's parent by login name.
/// Since phase 2 betting-service no longer reads this copy for visibility (accounts-service's
/// tree decides; see AgentVisibilityIntegrationTests); the copy and these endpoints go in phase 3.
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

}
