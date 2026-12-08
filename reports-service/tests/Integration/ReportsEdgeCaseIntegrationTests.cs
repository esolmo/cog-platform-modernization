using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using ReportsService.Models;
using Xunit;

namespace ReportsService.Tests.Integration;

/// <summary>NULL legacy columns, input limits, readiness and hosting, against SQL Server.</summary>
[Collection("Reports Integration")]
public class ReportsEdgeCaseIntegrationTests(ReportsApiFactory factory) : IAsyncLifetime
{
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        await factory.ResetSeedDataAsync();
        _client = Authorized(factory);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private HttpClient Authorized(WebApplicationFactory<Program> host)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.GenerateTestJwt());
        return client;
    }

    // ─── Legacy rows with NULL columns ───────────────────────────────────────

    [Fact]
    public async Task WagerActivity_WithNullDescriptionAndGrade_ReadsAsEmptyAndZero()
    {
        await factory.ExecAsync("""
            INSERT INTO dbo.WagerActivitySeed (DocumentNumber, LoginId, TranDateTime, TranType, Amount, Description, GradeNum)
            VALUES ('DOC-N', 'desk1', '2026-06-01T10:00:00', 'Straight', 10, NULL, NULL)
            """);

        var rows = await _client.GetFromJsonAsync<List<WagerActivityRow>>("/api/reports/wagers?loginId=desk1&from=2026-06-01&to=2026-06-01");

        rows.Should().ContainSingle().Which.Should().Be(new WagerActivityRow("DOC-N", new DateTime(2026, 6, 1, 10, 0, 0), "Straight", 10m, string.Empty, 0));
    }

    [Fact]
    public async Task ChangedTransactions_WithNullColumns_ReadAsEmptyAndZero()
    {
        await factory.SeedCustomerAsync(500, "nullcust", agentId: 1);
        await factory.ExecAsync("""
            INSERT INTO dbo.UpdatedCustomerTransaction (idCustomer, UpdatedDateTime, TranType, Amount, Description, Reference)
            VALUES (500, '2026-06-01T10:00:00', NULL, NULL, NULL, NULL)
            """);

        var rows = await _client.GetFromJsonAsync<List<ChangedTransactionRow>>(
            "/api/reports/transactions?agentId=1&customerId=500&from=2026-06-01&to=2026-06-01");

        rows.Should().ContainSingle().Which.Should().Be(
            new ChangedTransactionRow(500, "nullcust", new DateTime(2026, 6, 1, 10, 0, 0), string.Empty, 0m, string.Empty, string.Empty));
    }

    [Fact]
    public async Task AgentSearch_WithNullNameEmailAndActiveFlag_ReadsAsEmptyAndInactive()
    {
        await factory.ExecAsync("""
            INSERT INTO dbo.AgentSearchSeed (IdAgent, AgentLoginName, FullName, Email, IsActive)
            VALUES (3, 'nullagent', NULL, NULL, NULL), (4, 'nullagent2', 'Full', 'a@b.test', 0)
            """);

        var rows = await _client.GetFromJsonAsync<List<AgentRow>>("/api/reports/agents?agentId=1&search=nullagent");

        rows.Should().BeEquivalentTo(new[]
        {
            new AgentRow(3, "nullagent", string.Empty, string.Empty, false),
            new AgentRow(4, "nullagent2", "Full", "a@b.test", false),
        });
    }

    [Fact]
    public async Task CustomerSearch_WithNullNameAndBalance_ReadsAsEmptyAndZero()
    {
        await factory.ExecAsync("""
            INSERT INTO dbo.CustomerSearchSeed (idCustomer, LoginName, FullName, IdAgent, Balance)
            VALUES (9, 'nullplay', NULL, 1, NULL)
            """);

        var rows = await _client.GetFromJsonAsync<List<CustomerRow>>("/api/reports/customers?agentId=1&search=nullplay");

        rows.Should().ContainSingle().Which.Should().Be(new CustomerRow(9, "nullplay", string.Empty, 1, 0m));
    }

    [Fact]
    public async Task PackageTracker_WithNullColumns_ReadsAsEmptyAndZero()
    {
        await factory.ExecAsync("""
            INSERT INTO dbo.PackageTrackerSeed (DocumentNumber, TranDate, Amount, Status, PackageTo, Reference, PackageService)
            VALUES (77, '2026-06-01T10:00:00', NULL, NULL, NULL, NULL, NULL)
            """);

        var rows = await _client.GetFromJsonAsync<List<PackageTrackerRow>>("/api/reports/packages?from=2026-06-01&to=2026-06-02");

        rows.Should().ContainSingle().Which.Should().Be(
            new PackageTrackerRow(77, new DateTime(2026, 6, 1, 10, 0, 0), 0m, string.Empty, string.Empty, string.Empty, string.Empty));
    }

    // ─── Input limits over HTTP ──────────────────────────────────────────────

    [Theory]
    [InlineData("/api/reports/wagers?loginId=desk1", "from and to are required.")]
    [InlineData("/api/reports/wagers?loginId=desk1&from=0001-01-01&to=2026-01-01", "after 1753")]
    [InlineData("/api/reports/wagers?loginId=abcdefghijklmnopqrstu&from=2026-01-01&to=2026-01-02", "at most 20")]
    [InlineData("/api/reports/transactions?agentId=1&from=2026-02-01&to=2026-01-01", "not be after")]
    [InlineData("/api/reports/packages?from=2026-01-01&to=9999-12-31", "before 9999")]
    [InlineData("/api/reports/agents?agentId=1&search=abcdefghijk", "at most 10")]
    [InlineData("/api/reports/customers?agentId=1&search=abcdefghijk", "at most 10")]
    public async Task InputTheProceduresCannotTake_Is400WithTheReason(string url, string reason)
    {
        var response = await _client.GetAsync(url);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain(reason);
    }

    // ─── Readiness ───────────────────────────────────────────────────────────

    [Fact]
    public async Task Readiness_IsHealthy_WhenTheDatabaseAnswers()
    {
        var response = await factory.CreateClient().GetAsync("/health/ready");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Readiness_FailsWithoutLeakingDetails_WhenTheDatabaseIsUnreachable_WhileLivenessStaysUp()
    {
        const string unreachable = "Server=127.0.0.1,1;Database=Nope;User Id=sa;Password=secret-value;Connect Timeout=1;TrustServerCertificate=True";
        using var host = factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = unreachable })));
        var client = host.CreateClient();

        var ready = await client.GetAsync("/health/ready");

        ready.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await ready.Content.ReadAsStringAsync()).Should().NotContain("secret-value").And.NotContain("127.0.0.1");
        (await client.GetAsync("/health/live")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // ─── Hosting ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task Swagger_IsServedInDevelopmentOnly()
    {
        using var development = factory.WithWebHostBuilder(b => b.UseEnvironment("Development"));

        var devResponse = await development.CreateClient().GetAsync("/swagger/v1/swagger.json");

        devResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        (await devResponse.Content.ReadAsStringAsync()).Should().Contain("Reports Service").And.Contain("/api/reports/wagers");
        (await factory.CreateClient().GetAsync("/swagger/v1/swagger.json")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Cors_AllowsOnlyTheConfiguredOrigins_AndNoneByDefault()
    {
        using var configured = factory.WithWebHostBuilder(b => b.UseSetting("AllowedOrigins:0", "https://reports.example.test"));

        var allowed = await Preflight(configured.CreateClient(), "https://reports.example.test");
        var refused = await Preflight(configured.CreateClient(), "https://evil.example.test");
        var byDefault = await Preflight(factory.CreateClient(), "https://reports.example.test");

        allowed.Headers.GetValues("Access-Control-Allow-Origin").Should().Equal("https://reports.example.test");
        refused.Headers.Contains("Access-Control-Allow-Origin").Should().BeFalse();
        byDefault.Headers.Contains("Access-Control-Allow-Origin").Should().BeFalse();
    }

    private static Task<HttpResponseMessage> Preflight(HttpClient client, string origin)
    {
        var request = new HttpRequestMessage(HttpMethod.Options, "/api/reports/agents");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "GET");
        return client.SendAsync(request);
    }
}
