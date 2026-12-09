using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using AccountsService.Data;
using AccountsService.Entities;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Testcontainers.MsSql;
using Xunit;

namespace AccountsService.Tests.Integration;

[Collection("Accounts Integration")]
public partial class AccountsIntegrationTests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory;
    private HttpClient _client = null!;

    public AccountsIntegrationTests(AccountsApiFactory factory)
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

    // ── GET /api/customers/{id} ──────────────────────────────────────────────────

    [Fact]
    public async Task GetCustomer_ExistingId_Returns200()
    {
        var customerId = await _factory.SeedCustomerAsync();
        var response = await _client.GetAsync($"/api/customers/{customerId}");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GetCustomer_UnknownId_Returns404()
    {
        var response = await _client.GetAsync("/api/customers/99999");
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // ── GET /api/customers/{id}/balance ──────────────────────────────────────────

    [Fact]
    public async Task GetBalance_ExistingCustomer_Returns200WithBalance()
    {
        var customerId = await _factory.SeedCustomerAsync();
        var response = await _client.GetAsync($"/api/customers/{customerId}/balance");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<BalanceResponse>();
        body!.CreditLimit.Should().Be(1000m);
    }

    // ── POST /api/customers ───────────────────────────────────────────────────────

    [Fact]
    public async Task CreateCustomer_ValidRequest_Returns201()
    {
        var agentId = await _factory.SeedAgentAsync();

        var response = await _client.PostAsJsonAsync("/api/customers", new
        {
            LoginName = "newcust",
            AgentId = agentId,
            CreditLimit = 500m,
            MaxStraightWager = 200m
        });

        response.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task CreateCustomer_DuplicateLoginName_Returns409()
    {
        var customerId = await _factory.SeedCustomerAsync(loginName: "duptest");
        var agentId = await _factory.SeedAgentAsync();

        var response = await _client.PostAsJsonAsync("/api/customers", new
        {
            LoginName = "duptest",
            AgentId = agentId,
            CreditLimit = 500m,
            MaxStraightWager = 200m
        });

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    // ── POST /api/transactions ────────────────────────────────────────────────────

    [Fact]
    public async Task CreateTransaction_Deposit_Returns201AndUpdatesBalance()
    {
        var customerId = await _factory.SeedCustomerAsync();

        var response = await _client.PostAsJsonAsync("/api/transactions", new
        {
            CustomerId = customerId,
            Code = "Credit",
            Type = "Wire",
            Amount = 250m,
            Description = "Test deposit",
            EnteredBy = "admin"
        });

        response.StatusCode.Should().Be(HttpStatusCode.Created);

        var balanceResp = await _client.GetAsync($"/api/customers/{customerId}/balance");
        var balance = await balanceResp.Content.ReadFromJsonAsync<BalanceResponse>();
        balance!.CurrentBalance.Should().Be(250m);
    }

    // ── GET /api/customers/by-agent/{agentId} ─────────────────────────────────────

    [Fact]
    public async Task GetAgentCustomers_ReturnsOnlyThatAgentsCustomers()
    {
        var agent1 = await _factory.SeedAgentAsync();
        var agent2 = await _factory.SeedAgentAsync();
        await _factory.SeedCustomerAsync(agentId: agent1);
        await _factory.SeedCustomerAsync(agentId: agent1);
        await _factory.SeedCustomerAsync(agentId: agent2);

        var response = await _client.GetAsync($"/api/customers/by-agent/{agent1}");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var page = await response.Content.ReadFromJsonAsync<PagedCustomers>();
        var customers = page!.Items;
        customers.Should().HaveCount(2);
        customers.Should().AllSatisfy(c => c.AgentId.Should().Be(agent1));
    }

    // ── GET /api/transactions/by-agent/{agentId} ─────────────────────────────────

    [Fact]
    public async Task AgentTransactions_ListTheSubtreesPlayers_InSqlServer_AndOnlyForThoseWhoMaySeeThem()
    {
        var master = await _factory.SeedAgentAsync();
        var sub    = await _factory.SeedAgentAsync(parentAgentId: master);
        var other  = await _factory.SeedAgentAsync();
        var subPlayer    = await _factory.SeedCustomerAsync(agentId: sub);
        var masterPlayer = await _factory.SeedCustomerAsync(agentId: master);
        var otherPlayer  = await _factory.SeedCustomerAsync(agentId: other);
        foreach (var (customer, code, amount) in new[] { (subPlayer, "Credit", 300m), (masterPlayer, "Credit", 50m), (masterPlayer, "Debit", 20m), (otherPlayer, "Credit", 999m) })
            (await _client.PostAsJsonAsync("/api/transactions", new { CustomerId = customer, Code = code, Type = "Cash", Amount = amount, EnteredBy = "admin" }))
                .StatusCode.Should().Be(HttpStatusCode.Created);
        var from = Uri.EscapeDataString(DateTimeOffset.UtcNow.AddHours(-1).ToString("o"));
        var to   = Uri.EscapeDataString(DateTimeOffset.UtcNow.AddHours(1).ToString("o"));
        using var masterClient = ClientWith(_factory.GenerateAgentJwt(master, role: "MasterAgent"));
        using var subClient    = ClientWith(_factory.GenerateAgentJwt(sub, role: "SubAgent"));

        var response = await masterClient.GetAsync($"/api/transactions/by-agent/{master}?from={from}&to={to}&categories=Deposit,Withdrawal&pageSize=2");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var json = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement;
        root.GetProperty("totalCount").GetInt32().Should().Be(3);
        root.GetProperty("totalCredits").GetDecimal().Should().Be(350m);
        root.GetProperty("totalDebits").GetDecimal().Should().Be(20m);
        var items = root.GetProperty("items").EnumerateArray().ToList();
        items.Should().HaveCount(2);
        items[0].GetProperty("category").GetString().Should().Be("Withdrawal");
        items[0].GetProperty("customerId").GetInt32().Should().Be(masterPlayer);
        (await subClient.GetAsync($"/api/transactions/by-agent/{master}?from={from}&to={to}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await masterClient.GetAsync($"/api/transactions/by-agent/{master}?from={from}&to={to}&categories=Bribe")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // ── GET /api/agents/{agentId}/ip-report ─────────────────────────────────────

    [Fact]
    public async Task IpReport_ChecksTheAgent_AndSays503WhenSignInHistoryIsUnreachable()
    {
        var master = await _factory.SeedAgentAsync();
        var sub    = await _factory.SeedAgentAsync(parentAgentId: master);
        await _factory.SeedCustomerAsync(agentId: sub);
        using var subClient = ClientWith(_factory.GenerateAgentJwt(sub, role: "SubAgent"));

        (await subClient.GetAsync($"/api/agents/{master}/ip-report")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await _client.GetAsync($"/api/agents/{master}/ip-report?days=29")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        // No auth-service runs beside these tests: its players are read, then the history call fails.
        (await subClient.GetAsync($"/api/agents/{sub}/ip-report?days=7")).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
    }

    // ── Tenancy (review finding #2) ─────────────────────────────────────────────

    [Fact]
    public async Task SubAgent_ManagesItsOwnCustomers_NotItsParentsNorItsSiblings()
    {
        var master  = await _factory.SeedAgentAsync();
        var sub     = await _factory.SeedAgentAsync(parentAgentId: master);
        var sibling = await _factory.SeedAgentAsync(parentAgentId: master);
        var ownCustomer     = await _factory.SeedCustomerAsync(agentId: sub);
        var siblingCustomer = await _factory.SeedCustomerAsync(agentId: sibling);
        var masterCustomer  = await _factory.SeedCustomerAsync(agentId: master);
        using var subClient = ClientWith(_factory.GenerateAgentJwt(sub, role: "SubAgent"));

        var own = await subClient.GetAsync($"/api/customers/by-agent/{sub}");
        own.StatusCode.Should().Be(HttpStatusCode.OK);
        (await own.Content.ReadFromJsonAsync<PagedCustomers>())!.Items.Should().ContainSingle(c => c.Id == ownCustomer);
        (await subClient.GetAsync($"/api/customers/{ownCustomer}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await subClient.PostAsJsonAsync("/api/transactions", new
        {
            CustomerId = ownCustomer, Code = "Credit", Type = "Cash", Amount = 10m, Description = "Sub-agent deposit", EnteredBy = "sub"
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        (await subClient.GetAsync($"/api/customers/by-agent/{sibling}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await subClient.GetAsync($"/api/customers/{siblingCustomer}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await subClient.GetAsync($"/api/customers/{masterCustomer}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await subClient.PostAsJsonAsync("/api/transactions", new
        {
            CustomerId = masterCustomer, Code = "Credit", Type = "Cash", Amount = 10m
        })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Agent_CannotReadAnotherAgentsCustomer()
    {
        var ownAgent   = await _factory.SeedAgentAsync();
        var otherAgent = await _factory.SeedAgentAsync();
        var ownCustomer   = await _factory.SeedCustomerAsync(agentId: ownAgent);
        var otherCustomer = await _factory.SeedCustomerAsync(agentId: otherAgent);
        using var agentClient = ClientWith(_factory.GenerateAgentJwt(ownAgent));

        (await agentClient.GetAsync($"/api/customers/{ownCustomer}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await agentClient.GetAsync($"/api/customers/{otherCustomer}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await agentClient.PostAsJsonAsync("/api/transactions", new
        {
            CustomerId = otherCustomer, Code = "Credit", Type = "Cash", Amount = 10m
        })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task CreateTransaction_AmountOutOfRange_Returns400()
    {
        var customerId = await _factory.SeedCustomerAsync();

        var response = await _client.PostAsJsonAsync("/api/transactions", new
        {
            CustomerId = customerId, Code = "Credit", Type = "Cash", Amount = -50m
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // ── Directory (review finding #20, phase 1) ──────────────────────────────────

    [Fact]
    public async Task Directory_RequiresServiceToken()
    {
        var customerId = await _factory.SeedCustomerAsync();

        (await _client.GetAsync($"/api/directory/customers/{customerId}"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden, "an Admin user token is not a service token");
        var agentId = await _factory.SeedAgentAsync();
        (await _client.GetAsync($"/api/directory/agents/{agentId}/ancestry"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden, "an agent tree is for services only");
    }

    [Fact]
    public async Task Directory_ReturnsCustomerByIdAndLogin_404ForUnknown()
    {
        var customerId = await _factory.SeedCustomerAsync(loginName: "dircust");
        using var service = ClientWith(_factory.GenerateServiceJwt());

        var byId = await service.GetFromJsonAsync<Cog.ServiceDefaults.Directory.DirectoryCustomer>(
            $"/api/directory/customers/{customerId}");
        byId!.LoginName.Should().Be("dircust");
        byId.CanWager.Should().BeTrue();
        byId.WagerLimits!.MaxStraight.Should().Be(500m);

        var byLogin = await service.GetFromJsonAsync<Cog.ServiceDefaults.Directory.DirectoryCustomer>(
            "/api/directory/customers/by-login/dircust");
        byLogin!.Id.Should().Be(customerId);

        var missing = await service.GetAsync("/api/directory/customers/987654");
        missing.StatusCode.Should().Be(HttpStatusCode.NotFound);
        // The client tells the directory's 404 from a stray one by this marker.
        (await missing.Content.ReadAsStringAsync()).Should().Contain(Cog.ServiceDefaults.Directory.DirectoryProblemTypes.NotFound);
        (await service.GetAsync("/api/directory/customers/by-login/nobody")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Directory_AgentSubtree_ReturnsDescendants()
    {
        var master = await _factory.SeedAgentAsync();
        var child = await _factory.SeedAgentAsync(parentAgentId: master);
        var grandchild = await _factory.SeedAgentAsync(parentAgentId: child);
        var unrelated = await _factory.SeedAgentAsync();
        using var service = ClientWith(_factory.GenerateServiceJwt());

        var subtree = await service.GetFromJsonAsync<Cog.ServiceDefaults.Directory.DirectoryAgentSubtree>(
            $"/api/directory/agents/{master}/subtree");

        subtree!.AgentIds.Should().BeEquivalentTo([master, child, grandchild]);
        subtree.AgentIds.Should().NotContain(unrelated);
        (await service.GetAsync("/api/directory/agents/987654/subtree")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var ancestry = await service.GetFromJsonAsync<Cog.ServiceDefaults.Directory.DirectoryAgentAncestry>(
            $"/api/directory/agents/{grandchild}/ancestry");
        ancestry!.AgentIds.Should().Equal(grandchild, child, master);
        (await service.GetAsync("/api/directory/agents/987654/ancestry")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // ── Ledger (review finding #4) ───────────────────────────────────────────────

    [Fact]
    public async Task Ledger_RequiresServiceToken()
    {
        var customerId = await _factory.SeedCustomerAsync();

        var response = await _client.PostAsJsonAsync("/api/ledger/holds",
            new { Reference = "w-admin", CustomerId = customerId, Amount = 10m });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden, "an Admin user token is not a service token");
    }

    [Fact]
    public async Task Ledger_HoldAndSettle_MovesMoneyOnce()
    {
        var customerId = await _factory.SeedCustomerAsync(loginName: "ledgercust");
        using var service = ClientWith(_factory.GenerateServiceJwt());

        var hold = await service.PostAsJsonAsync("/api/ledger/holds",
            new { Reference = "betting:wager:1", CustomerLoginName = "ledgercust", Amount = 110m });
        hold.StatusCode.Should().Be(HttpStatusCode.OK);

        var settle = await service.PostAsJsonAsync("/api/ledger/holds/betting:wager:1/settle", new { NetAmount = 100m });
        var again  = await service.PostAsJsonAsync("/api/ledger/holds/betting:wager:1/settle", new { NetAmount = 100m });
        settle.StatusCode.Should().Be(HttpStatusCode.OK);
        again.StatusCode.Should().Be(HttpStatusCode.OK);

        var balance = await (await _client.GetAsync($"/api/customers/{customerId}/balance"))
            .Content.ReadFromJsonAsync<BalanceResponse>();
        balance!.CurrentBalance.Should().Be(100m);
        balance.AvailableCredit.Should().Be(1100m);
    }

    [Fact]
    public async Task Ledger_ConcurrentHolds_NeverExceedAvailableCredit()
    {
        // Credit limit 1000: of ten concurrent 200 holds exactly five may succeed (no lost updates).
        var customerId = await _factory.SeedCustomerAsync();
        var token = _factory.GenerateServiceJwt();

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(async i =>
        {
            using var client = ClientWith(token);
            return await client.PostAsJsonAsync("/api/ledger/holds",
                new { Reference = $"race:{i}", CustomerId = customerId, Amount = 200m });
        }));

        responses.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(5);
        responses.Count(r => r.StatusCode == HttpStatusCode.UnprocessableEntity).Should().Be(5);
        var balance = await (await _client.GetAsync($"/api/customers/{customerId}/balance"))
            .Content.ReadFromJsonAsync<BalanceResponse>();
        balance!.AvailableCredit.Should().Be(0m);
    }

    [Fact]
    public async Task Ledger_SameReferenceConcurrently_HoldsOnce()
    {
        var customerId = await _factory.SeedCustomerAsync();
        var token = _factory.GenerateServiceJwt();

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(async _ =>
        {
            using var client = ClientWith(token);
            return await client.PostAsJsonAsync("/api/ledger/holds",
                new { Reference = "dup:1", CustomerId = customerId, Amount = 100m });
        }));

        responses.Should().OnlyContain(r => r.StatusCode == HttpStatusCode.OK);
        var balance = await (await _client.GetAsync($"/api/customers/{customerId}/balance"))
            .Content.ReadFromJsonAsync<BalanceResponse>();
        balance!.AvailableCredit.Should().Be(900m);
    }

    private HttpClient ClientWith(string token)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    // ── /health ───────────────────────────────────────────────────────────────────

    [Fact]
    public async Task HealthLive_Returns200()
    {
        var response = await _client.GetAsync("/health/live");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private record BalanceResponse(decimal CreditLimit, decimal CurrentBalance, decimal AvailableCredit);
    private record CustomerSummary(int Id, string LoginName, int AgentId);
    private record PagedCustomers(List<CustomerSummary> Items, int TotalCount, int Page, int PageSize);
}

[CollectionDefinition("Accounts Integration")]
public class AccountsIntegrationCollection : ICollectionFixture<AccountsApiFactory> { }

public class AccountsApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly MsSqlContainer _sql = new MsSqlBuilder()
        .WithImage("mcr.microsoft.com/mssql/server:2022-latest")
        .WithPassword("Integration_Test_P@ss1")
        .Build();

    private int _agentSeed;
    private int _customerSeed;

    public async Task InitializeAsync() => await _sql.StartAsync();

    public new async Task DisposeAsync() => await _sql.DisposeAsync();

    /// <summary>The test database, for tests that build their own contexts (e.g. to inject a race).</summary>
    public string ConnectionString => GetTestConnectionString();

    private string GetTestConnectionString() => ConnectionStringFor("AccountsServiceTest");

    /// <summary>A connection string for another database on the same SQL container.</summary>
    public string ConnectionStringFor(string database) =>
        new SqlConnectionStringBuilder(_sql.GetConnectionString()) { InitialCatalog = database }.ConnectionString;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        // The signing key is no longer in appsettings.json (secrets come from the environment / k8s Secret).
        builder.UseSetting("Jwt:SecretKey", TestSigningKey);
        builder.ConfigureServices(services =>
        {
            var desc = services.SingleOrDefault(d =>
                d.ServiceType == typeof(DbContextOptions<AccountsDbContext>));
            if (desc != null) services.Remove(desc);

            services.AddDbContext<AccountsDbContext>(o => o.UseSqlServer(GetTestConnectionString(),
                sql => sql.EnableRetryOnFailure(maxRetryCount: 5)));
        });
    }

    public const string TestSigningKey = Cog.ServiceDefaults.Security.JwtSigningKeyGuard.DevelopmentSigningKey;

    /// <summary>Admin token, matching the claim shape auth-service's TokenService issues.</summary>
    public string GenerateTestJwt() => GenerateJwt("testadmin", "Employee", domainId: null, "Admin");

    /// <summary>Token for an agent login whose domain_id is the accounts agent id.</summary>
    public string GenerateAgentJwt(int agentId, string role = "Agent") => GenerateJwt($"agent{agentId}", "Agent", agentId, role);

    /// <summary>Service token, as minted by Cog.ServiceDefaults' ServiceTokenProvider.</summary>
    public string GenerateServiceJwt() => GenerateJwt("betting-service", "Service", domainId: null, "Service");

    /// <summary>Staff (Employee) token with its role's permission claims, as auth-service issues it.</summary>
    public string GenerateStaffJwt(string role, params string[] permissions) =>
        GenerateJwt(role.ToLowerInvariant() + "1", "Employee", domainId: null, [role], permissions);

    private static string GenerateJwt(string loginName, string userType, int? domainId, params string[] roles) =>
        GenerateJwt(loginName, userType, domainId, roles, []);

    private static string GenerateJwt(
        string loginName, string userType, int? domainId, string[] roles, string[] permissions)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(TestSigningKey));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, "1"),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new("login_name", loginName),
            new("user_type", userType),
        };
        if (domainId is not null) claims.Add(new Claim("domain_id", domainId.Value.ToString()));
        claims.AddRange(roles.Select(r => new Claim(ClaimTypes.Role, r)));
        claims.AddRange(permissions.Select(p => new Claim("permission", p)));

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
        var db = scope.ServiceProvider.GetRequiredService<AccountsDbContext>();
        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync();
    }

    public async Task<int> SeedAgentAsync(int? parentAgentId = null)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AccountsDbContext>();
        var agent = new Agent
        {
            LoginName = $"agent{Interlocked.Increment(ref _agentSeed)}",
            AgentType = AgentType.Agent,
            CreditLimitMax = 100000m,
            WagerLimitMax = 10000m,
            ParentAgentId = parentAgentId,
            CreatedBy = "seed"
        };
        db.Agents.Add(agent);
        await db.SaveChangesAsync();
        return agent.Id;
    }

    public async Task<int> SeedCustomerAsync(string? loginName = null, int agentId = 0)
    {
        if (agentId == 0) agentId = await SeedAgentAsync();

        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AccountsDbContext>();
        var suffix = Interlocked.Increment(ref _customerSeed);
        var customer = new Customer
        {
            LoginName = loginName ?? $"cust{suffix}",
            AgentId = agentId,
            Status = CustomerStatus.Active,
            OddsFormat = OddsFormat.American,
            CreatedBy = "seed"
        };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        db.Add(new CustomerBalance { CustomerId = customer.Id, CreditLimit = 1000m });
        db.Add(new CustomerLimits
        {
            CustomerId = customer.Id,
            MaxStraightWager = 500m, MaxParlayWager = 200m,
            MaxParlayPayout = 5000m, MaxTeaserWager = 200m,
            MaxIfBetWager = 200m, MaxLotteryPick3 = 100m,
            MaxLotteryPick4 = 100m, HardCreditLimit = 10000m
        });
        await db.SaveChangesAsync();
        return customer.Id;
    }
}
