using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Cog.ServiceDefaults.Directory;
using Cog.ServiceDefaults.Ledger;
using Cog.ServiceDefaults.Security;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Cog.ServiceDefaults.Tests;

/// <summary>How services wire up the accounts clients, and the shapes they read.</summary>
public class ClientRegistrationTests
{
    private sealed class FixedToken : IServiceTokenProvider
    {
        public string GetToken() => "svc-token";
    }

    private static ServiceProvider Build(Dictionary<string, string?> settings, Action<IServiceCollection, IConfiguration> register)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IServiceTokenProvider, FixedToken>();
        services.AddTransient<ServiceTokenHandler>();
        register(services, configuration);
        return services.BuildServiceProvider();
    }

    private static HttpClient NamedClient(ServiceProvider provider, string name) =>
        provider.GetRequiredService<IHttpClientFactory>().CreateClient(name);

    [Fact]
    public void Ledger_client_defaults_to_local_accounts_service_and_serves_both_interfaces()
    {
        using var provider = Build(new(), (s, c) => s.AddAccountsLedgerClient(c));

        var http = NamedClient(provider, AccountsLedgerClient.HttpClientName);
        http.BaseAddress.Should().Be(new Uri("http://localhost:5020/"));
        http.Timeout.Should().Be(TimeSpan.FromSeconds(10));
        provider.GetRequiredService<IAccountsLedgerClient>().Should().BeOfType<AccountsLedgerClient>();
        provider.GetRequiredService<IAccountsBalanceClient>().Should().BeOfType<AccountsLedgerClient>();
    }

    [Fact]
    public void Ledger_client_uses_the_configured_base_url_with_one_trailing_slash()
    {
        using var provider = Build(new() { ["Services:AccountsService:BaseUrl"] = "http://accounts:8080/" },
            (s, c) => s.AddAccountsLedgerClient(c));

        NamedClient(provider, AccountsLedgerClient.HttpClientName).BaseAddress.Should().Be(new Uri("http://accounts:8080/"));
    }

    [Fact]
    public void Directory_client_reads_its_options_and_base_url()
    {
        using var provider = Build(new()
        {
            ["Services:AccountsService:BaseUrl"] = "http://accounts:8080",
            ["Services:AccountsService:Directory:CustomerCacheDuration"] = "00:00:07",
        }, (s, c) => s.AddAccountsDirectoryClient(c));

        var http = NamedClient(provider, AccountsDirectoryClient.HttpClientName);
        http.BaseAddress.Should().Be(new Uri("http://accounts:8080/"));
        http.Timeout.Should().Be(TimeSpan.FromSeconds(5));
        provider.GetRequiredService<IAccountsDirectoryClient>().Should().BeOfType<AccountsDirectoryClient>();
        provider.GetRequiredService<AccountsDirectoryOptions>().CustomerCacheDuration.Should().Be(TimeSpan.FromSeconds(7));
        provider.GetRequiredService<IMemoryCache>().Should().NotBeNull();
        provider.GetRequiredService<AccountsDirectoryRuntime>().Should().NotBeNull();
    }

    [Fact]
    public void Directory_client_defaults_without_configuration()
    {
        using var provider = Build(new(), (s, c) => s.AddAccountsDirectoryClient(c));

        NamedClient(provider, AccountsDirectoryClient.HttpClientName).BaseAddress.Should().Be(new Uri("http://localhost:5020/"));
        provider.GetRequiredService<AccountsDirectoryOptions>().Should().NotBeNull();
    }

    [Fact]
    public void Directory_contracts_read_the_json_accounts_service_sends()
    {
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        var customer = JsonSerializer.Deserialize<DirectoryCustomer>("""
            {"id":7,"loginName":"p7","agentId":3,"status":"Active","canWager":true,
             "wagerLimits":{"maxStraight":500,"maxParlay":200,"maxParlayPayout":5000,"maxParlayLegs":8,"maxTeaser":100,"maxIfBet":50,"minWager":5}}
            """, web)!;
        var subtree = JsonSerializer.Deserialize<DirectoryAgentSubtree>("""{"agentId":3,"agentIds":[3,9]}""", web)!;
        var ancestry = JsonSerializer.Deserialize<DirectoryAgentAncestry>("""{"agentId":9,"agentIds":[9,3,1]}""", web)!;

        customer.Should().Be(customer with { });
        (customer.Id, customer.LoginName, customer.AgentId, customer.Status, customer.CanWager).Should().Be((7, "p7", 3, "Active", true));
        customer.WagerLimits.Should().Be(new DirectoryWagerLimits(500, 200, 5000, 8, 100, 50, 5));
        subtree.AgentIds.Should().Equal(3, 9);
        ancestry.AgentIds.Should().Equal(9, 3, 1);
    }

    private static (AccountsDirectoryClient Client, List<string> Paths) Directory(Func<HttpResponseMessage> respond)
    {
        var paths = new List<string>();
        var http = new HttpClient(new Stub(r => { paths.Add(r.RequestUri!.PathAndQuery); return respond(); }))
        {
            BaseAddress = new Uri("http://accounts.test/"),
        };
        return (new AccountsDirectoryClient(http, new MemoryCache(new MemoryCacheOptions()), new AccountsDirectoryOptions(),
            new AccountsDirectoryRuntime(), NullLogger<AccountsDirectoryClient>.Instance), paths);
    }

    private sealed class Stub(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(respond(request));
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task Directory_treats_a_null_body_as_unavailable_not_as_a_customer()
    {
        var (client, _) = Directory(() => Json(HttpStatusCode.OK, "null"));

        var result = await client.GetCustomerAsync(7, default);

        result.Outcome.Should().Be(DirectoryOutcome.Unavailable);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("""{"type":404}""")]
    [InlineData("""{"title":"Not Found"}""")]
    public async Task Directory_treats_a_404_without_its_problem_type_as_unavailable(string body)
    {
        var (client, _) = Directory(() => Json(HttpStatusCode.NotFound, body));

        (await client.GetCustomerAsync(7, default)).Outcome.Should().Be(DirectoryOutcome.Unavailable);
    }

    private static AccountsLedgerClient Ledger(Func<HttpResponseMessage> respond) =>
        new(new HttpClient(new Stub(_ => respond())) { BaseAddress = new Uri("http://accounts.test/") },
            NullLogger<AccountsLedgerClient>.Instance);

    [Theory]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    [InlineData("""{"other":1}""")]
    [InlineData("""{"availableCredit":"450"}""")]
    public async Task Ledger_reports_no_available_credit_when_the_body_does_not_carry_a_number(string body)
    {
        var result = await Ledger(() => Json(HttpStatusCode.OK, body))
            .HoldAsync("ref", LedgerCustomer.ByLoginName("p1"), 10m, "Straight", default);

        result.IsSuccess.Should().BeTrue();
        result.AvailableCredit.Should().BeNull();
    }

    [Fact]
    public async Task Ledger_reads_a_PascalCase_available_credit()
    {
        var result = await Ledger(() => Json(HttpStatusCode.OK, """{"AvailableCredit":12.5}"""))
            .HoldAsync("ref", LedgerCustomer.ByLoginName("p1"), 10m, "Straight", default);

        result.AvailableCredit.Should().Be(12.5m);
    }

    [Fact]
    public void Principal_extension_and_accessor_read_the_current_user()
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim(CogClaimTypes.LoginName, "bob")], "Bearer"));
        var accessor = new HttpContextCurrentPrincipalAccessor(new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = user } });

        user.ToCogPrincipal().LoginName.Should().Be("bob");
        accessor.Current.LoginName.Should().Be("bob");
        // Outside a request (HttpContextAccessor shares one AsyncLocal, so clear it): anonymous.
        new HttpContextCurrentPrincipalAccessor(new HttpContextAccessor { HttpContext = null }).Current.IsAuthenticated.Should().BeFalse();
    }
}
