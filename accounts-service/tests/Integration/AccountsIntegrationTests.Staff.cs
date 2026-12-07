using System.Net;
using System.Net.Http.Json;
using Cog.ServiceDefaults.Security;
using FluentAssertions;
using Xunit;

namespace AccountsService.Tests.Integration;

/// <summary>
/// Staff roles over HTTP, with the permissions auth-service's StaffRoles migration gives them.
/// Staff are not tied to an agent hierarchy: their permissions decide what they may do anywhere.
/// </summary>
public partial class AccountsIntegrationTests
{
    private string CashierToken() => _factory.GenerateStaffJwt(CogRoles.Cashier,
        CogPermissions.AccountsRead, CogPermissions.AccountsDeposit, CogPermissions.AccountsWithdraw);

    private string AgentManagerToken() => _factory.GenerateStaffJwt(CogRoles.AgentManager,
        CogPermissions.AccountsRead, CogPermissions.AccountsWrite, CogPermissions.AccountsDeposit,
        CogPermissions.AccountsWithdraw, CogPermissions.AgentsRead, CogPermissions.AgentsManage, CogPermissions.WagersRead);

    private string ReadOnlyToken() => _factory.GenerateStaffJwt(CogRoles.ReadOnly,
        CogPermissions.WagersRead, CogPermissions.LinesRead, CogPermissions.AccountsRead,
        CogPermissions.AgentsRead, CogPermissions.ReportsView);

    private static object Transaction(int customerId, string code, string type, decimal amount = 25m) =>
        new { CustomerId = customerId, Code = code, Type = type, Amount = amount, Description = "staff test" };

    [Fact]
    public async Task Cashier_FindsAnyCustomer_AndPostsDepositsAndWithdrawals()
    {
        var customer = await _factory.SeedCustomerAsync(loginName: "walkin");
        using var cashier = ClientWith(CashierToken());

        var search = await cashier.GetAsync("/api/customers?search=walkin");
        search.StatusCode.Should().Be(HttpStatusCode.OK);
        (await search.Content.ReadFromJsonAsync<PagedCustomers>())!.Items.Should().ContainSingle(c => c.Id == customer);
        (await cashier.GetAsync($"/api/customers/by-login/walkin")).StatusCode.Should().Be(HttpStatusCode.OK);

        (await cashier.PostAsJsonAsync("/api/transactions", Transaction(customer, "Credit", "Cash", 100m)))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        (await cashier.PostAsJsonAsync("/api/transactions", Transaction(customer, "Debit", "Wire", 40m)))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        (await cashier.GetAsync($"/api/transactions/by-customer/{customer}")).StatusCode.Should().Be(HttpStatusCode.OK);

        var balance = await (await cashier.GetAsync($"/api/customers/{customer}/balance")).Content.ReadFromJsonAsync<BalanceResponse>();
        balance!.CurrentBalance.Should().Be(60m);
    }

    [Fact]
    public async Task Cashier_CannotAdjust_EditCustomers_OrManageAgents()
    {
        var agent    = await _factory.SeedAgentAsync();
        var customer = await _factory.SeedCustomerAsync(agentId: agent);
        using var cashier = ClientWith(CashierToken());

        (await cashier.PostAsJsonAsync("/api/transactions", Transaction(customer, "Credit", "CreditAdjustment")))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await cashier.PostAsJsonAsync("/api/transactions/batch", new
        {
            Transactions = new[] { Transaction(customer, "Credit", "Cash"), Transaction(customer, "Credit", "FreePlay") }
        })).StatusCode.Should().Be(HttpStatusCode.Forbidden, "one adjustment in the batch is enough to refuse it");
        (await cashier.PostAsJsonAsync("/api/customers", new { LoginName = "nope", AgentId = agent, CreditLimit = 1m }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await cashier.GetAsync("/api/agents")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await cashier.PostAsync($"/api/agents/{agent}/deactivate", null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task AgentManager_ManagesCustomersAndAgents_AcrossTheBook()
    {
        var agentA   = await _factory.SeedAgentAsync();
        var agentB   = await _factory.SeedAgentAsync();
        var customer = await _factory.SeedCustomerAsync(agentId: agentA);
        using var manager = ClientWith(AgentManagerToken());

        (await manager.GetAsync("/api/agents")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await manager.GetAsync($"/api/customers/by-agent/{agentB}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await manager.PostAsJsonAsync("/api/transactions", Transaction(customer, "Credit", "CreditAdjustment")))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        (await manager.PostAsJsonAsync($"/api/customers/{customer}/agent", new { NewAgentId = agentB }))
            .IsSuccessStatusCode.Should().BeTrue();
        (await manager.PostAsync($"/api/customers/{customer}/suspend", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await manager.PostAsync($"/api/agents/{agentA}/deactivate", null)).StatusCode.Should().NotBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ReadOnly_ViewsEverything_ChangesNothing()
    {
        var agent    = await _factory.SeedAgentAsync();
        var customer = await _factory.SeedCustomerAsync(agentId: agent);
        using var readOnly = ClientWith(ReadOnlyToken());

        (await readOnly.GetAsync("/api/customers")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await readOnly.GetAsync($"/api/customers/{customer}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await readOnly.GetAsync("/api/agents")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await readOnly.GetAsync($"/api/agents/{agent}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await readOnly.GetAsync("/api/agents/position-summary")).StatusCode.Should().Be(HttpStatusCode.OK);

        (await readOnly.PostAsJsonAsync("/api/transactions", Transaction(customer, "Credit", "Cash")))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await readOnly.PostAsync($"/api/customers/{customer}/suspend", null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await readOnly.PostAsync($"/api/agents/{agent}/deactivate", null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task StaffWithoutAccountsPermissions_IsTurnedAway()
    {
        var customer = await _factory.SeedCustomerAsync();
        using var linesMaker = ClientWith(_factory.GenerateStaffJwt(CogRoles.LinesMaker,
            CogPermissions.LinesRead, CogPermissions.LinesWrite, CogPermissions.LinesShade, CogPermissions.WagersRead));

        (await linesMaker.GetAsync("/api/customers")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await linesMaker.GetAsync($"/api/customers/{customer}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await linesMaker.GetAsync("/api/agents")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
