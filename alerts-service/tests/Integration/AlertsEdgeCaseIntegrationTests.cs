using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using AlertsService.Data;
using AlertsService.Entities;
using AlertsService.Models;
using AlertsService.Services;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AlertsService.Tests.Integration;

/// <summary>Validation, filters, VIP email once-only and races, against SQL Server.</summary>
[Collection("Alerts Integration")]
public class AlertsEdgeCaseIntegrationTests(AlertsApiFactory factory) : IAsyncLifetime
{
    public Task InitializeAsync() => factory.ResetDatabaseAsync();
    public Task DisposeAsync()    => Task.CompletedTask;

    private HttpClient Client(WebApplicationFactory<Program>? host = null, string? token = null)
    {
        var client = (host ?? factory).CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token ?? factory.GenerateTestJwt());
        return client;
    }

    private AlertsDbContext NewContext(params IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<AlertsDbContext>()
            .UseSqlServer(factory.ConnectionString)
            .AddInterceptors(interceptors)
            .Options);

    private static object CreateBody(
        int wagerType = 1, int alertType = 1, string login = "cust", string inet = "INET-1",
        decimal amount = 10m, string description = "d", DateTime? expiresAt = null, int customerId = 5) => new
    {
        WagerNumber = 1, AgentId = 10, CustomerId = customerId, CustomerLoginName = login, InetWagerNumber = inet,
        WagerType = wagerType, AlertType = alertType, Amount = amount, Description = description,
        ExpiresAt = expiresAt ?? DateTime.UtcNow.AddHours(1),
    };

    // ─── Validation ──────────────────────────────────────────────────────────

    public static TheoryData<string, object> InvalidAlerts => new()
    {
        { "WagerType",         CreateBody(wagerType: 99) },
        { "AlertType",         CreateBody(alertType: 5) },
        { "CustomerLoginName", CreateBody(login: new string('c', 21)) },
        { "CustomerLoginName", CreateBody(login: "") },
        { "InetWagerNumber",   CreateBody(inet: new string('9', 51)) },
        { "Amount",            CreateBody(amount: -0.01m) },
        { "Description",       CreateBody(description: new string('d', 501)) },
        { "ExpiresAt",         CreateBody(expiresAt: DateTime.UtcNow.AddMinutes(-1)) },
        { "CustomerId",        CreateBody(customerId: 0) },
    };

    [Theory]
    [MemberData(nameof(InvalidAlerts))]
    public async Task CreateAlert_WithAnInvalidField_Is400_AndStoresNothing(string field, object body)
    {
        var response = await Client().PostAsJsonAsync("/api/alerts", body);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain(field);
        await using var db = NewContext();
        (await db.AlertTickets.CountAsync()).Should().Be(0);
    }

    public static TheoryData<string, object> InvalidVipUpdates => new()
    {
        { "Email",     new { AgentId = 10, Customers = Array.Empty<object>(), Email = "desk@example.com\r\nBcc: x@evil.test" } },
        { "Email",     new { AgentId = 10, Customers = Array.Empty<object>(), Email = new string('a', 190) + "@example.com" } },
        { "LoginName", new { AgentId = 10, Customers = new[] { new { Id = 1, LoginName = new string('c', 21) } }, Email = "" } },
        { "Id",        new { AgentId = 10, Customers = new[] { new { Id = 0, LoginName = "amy" } }, Email = "" } },
        { "Customers", new { AgentId = 10, Customers = Enumerable.Range(1, UpdateVipRequest.MaxCustomers + 1).Select(i => new { Id = i, LoginName = $"c{i}" }), Email = "" } },
        { "AgentId",   new { AgentId = 0, Customers = Array.Empty<object>(), Email = "" } },
    };

    [Theory]
    [MemberData(nameof(InvalidVipUpdates))]
    public async Task UpdateVip_WithAnInvalidField_Is400(string field, object body)
    {
        var response = await Client().PutAsJsonAsync("/api/alerts/vip", body);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain(field);
    }

    [Fact]
    public async Task UpdateVip_WithNoEmail_IsAccepted_AndTurnsEmailsOff()
    {
        var client = Client();
        (await client.PutAsJsonAsync("/api/alerts/vip", new { AgentId = 10, Customers = Array.Empty<object>(), Email = "desk@example.com" }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await client.PutAsJsonAsync("/api/alerts/vip", new { AgentId = 10, Customers = Array.Empty<object>(), Email = (string?)null }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await client.GetFromJsonAsync<VipSettingsDto>("/api/alerts/vip/10"))!.Email.Should().BeEmpty();
    }

    // ─── Filters ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task SportsFilter_HidesTicketsWithALegInThatSport()
    {
        await using (var db = NewContext())
        {
            db.AlertTickets.AddRange(
                Ticket(1, leg: "NFLGAME1H"),
                Ticket(2, leg: "NBAGAMEGAME"),
                Ticket(3, leg: null));
            await db.SaveChangesAsync();
        }

        var shown = await Client().GetFromJsonAsync<List<AlertTicketDto>>("/api/alerts?agentId=10&sportsFilter=nfl_game_1h");

        shown!.Select(t => t.WagerNumber).Should().BeEquivalentTo([2, 3]);
        shown.Single(t => t.WagerNumber == 2).Details.Single().SportKey.Should().Be("NBAGAMEGAME");
    }

    private static AlertTicket Ticket(int wager, string? leg, bool vip = false) => new()
    {
        WagerNumber = wager, AgentId = 10, CustomerId = 100 + wager, CustomerLoginName = $"cust{wager}",
        InetWagerNumber = $"I-{wager}", WagerType = WagerType.Straight, AlertType = AlertType.Straight, Amount = 10m,
        Description = "d", IsVipAlert = vip, InsertedAt = DateTime.UtcNow, ExpiresAt = DateTime.UtcNow.AddHours(1),
        Details = leg is null ? [] : [new AlertDetail { Description = "leg", SportKey = leg }],
    };

    // ─── VIP alerts and their email ──────────────────────────────────────────

    private sealed class RecordingEmail : IEmailService
    {
        public ConcurrentBag<(string To, int AlertId)> Sent { get; } = [];

        public Task SendVipAlertEmailAsync(string toAddress, string subject, AlertTicketDto ticket, CancellationToken ct = default)
        {
            Sent.Add((toAddress, ticket.Id));
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task AVipCustomersAlert_IsEmailedOnce_HoweverOftenItIsPolled()
    {
        var email = new RecordingEmail();
        using var host = factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.RemoveAll<IEmailService>();
            s.AddSingleton<IEmailService>(email);
        }));
        var admin = Client(host);
        (await admin.PutAsJsonAsync("/api/alerts/vip",
            new { AgentId = 10, Customers = new[] { new { Id = 5, LoginName = "vipcust" } }, Email = "desk@example.com" }))
            .EnsureSuccessStatusCode();
        var created = await (await admin.PostAsJsonAsync("/api/alerts", CreateBody(login: "vipcust", customerId: 5)))
            .Content.ReadFromJsonAsync<AlertTicketDto>();
        (await admin.PostAsJsonAsync("/api/alerts", CreateBody(login: "plain", customerId: 6))).EnsureSuccessStatusCode();
        created!.IsVipAlert.Should().BeTrue();

        var agent = Client(host, factory.GenerateAgentJwt(10));
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ =>
            agent.GetAsync("/api/alerts?agentId=10&lastWagerNumber=0&sendVipEmail=true")));

        email.Sent.Should().Equal(("desk@example.com", created.Id));
        await using var db = NewContext();
        (await db.AlertTickets.SingleAsync(t => t.Id == created.Id)).VipEmailSentAt.Should().NotBeNull();
    }

    [Fact]
    public async Task ClaimingAVipEmail_SucceedsForExactlyOneOfManyConcurrentCallers()
    {
        int id;
        await using (var db = NewContext())
        {
            var vip = Ticket(1, leg: null, vip: true);
            db.AlertTickets.AddRange(vip, Ticket(2, leg: null));
            await db.SaveChangesAsync();
            id = vip.Id;
        }

        var claims = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            await using var db = NewContext();
            return await new AlertDataService(db, NullLogger<AlertDataService>.Instance).TryClaimVipEmailAsync(id);
        }));

        claims.Count(c => c).Should().Be(1);
        await using var check = NewContext();
        var service = new AlertDataService(check, NullLogger<AlertDataService>.Instance);
        (await service.TryClaimVipEmailAsync(id + 1)).Should().BeFalse("only VIP alerts are emailed");
        (await service.TryClaimVipEmailAsync(99_999)).Should().BeFalse();
    }

    /// <summary>Before the first save, another request creates the same agent's settings.</summary>
    private sealed class CompetingVipSettings(string connectionString, int agentId) : SaveChangesInterceptor
    {
        private int _fired;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
        {
            if (Interlocked.Exchange(ref _fired, 1) == 0)
            {
                await using var other = new AlertsDbContext(new DbContextOptionsBuilder<AlertsDbContext>()
                    .UseSqlServer(connectionString).Options);
                other.AgentVipSettings.Add(new AgentVipSettings
                {
                    AgentId = agentId, NotificationEmail = "other@example.com",
                    VipCustomers = [new AgentVipCustomer { CustomerId = 9, CustomerLoginName = "theirs" }],
                });
                await other.SaveChangesAsync(ct);
            }
            return result;
        }
    }

    [Fact]
    public async Task FirstVipUpdate_RacingAnotherRequest_IsAppliedOnTopInsteadOfFailing()
    {
        await using (var db = NewContext(new CompetingVipSettings(factory.ConnectionString, agentId: 10)))
        {
            await new AlertDataService(db, NullLogger<AlertDataService>.Instance).UpdateVipSettingsAsync(
                new UpdateVipRequest(10, [new VipCustomerRequest(5, "mine")], "desk@example.com"));
        }

        await using var check = NewContext();
        var settings = await check.AgentVipSettings.Include(v => v.VipCustomers).SingleAsync();
        settings.NotificationEmail.Should().Be("desk@example.com");
        settings.VipCustomers.Select(c => c.CustomerLoginName).Should().Equal("mine");
    }

    // ─── Hosting ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task Swagger_IsServedInDevelopmentOnly()
    {
        using var development = factory.WithWebHostBuilder(b => b.UseEnvironment("Development"));

        var devResponse = await development.CreateClient().GetAsync("/swagger/v1/swagger.json");

        devResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        (await devResponse.Content.ReadAsStringAsync()).Should().Contain("COG Alerts Service").And.Contain("\"bearer\"");
        (await factory.CreateClient().GetAsync("/swagger/v1/swagger.json")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task AFailedStartUpMigration_DoesNotStopTheService()
    {
        const string unreachable = "Server=127.0.0.1,1;Database=AlertsUnreachable;User Id=sa;Password=unused;Connect Timeout=1;TrustServerCertificate=True";
        using var development = factory.WithWebHostBuilder(b => b
            .UseEnvironment("Development")
            .UseSetting("ConnectionStrings:DefaultConnection", unreachable)
            .ConfigureTestServices(s =>
            {
                s.RemoveAll<DbContextOptions<AlertsDbContext>>();
                s.AddDbContext<AlertsDbContext>(o => o.UseSqlServer(unreachable));
            }));

        (await development.CreateClient().GetAsync("/health/live")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Cors_AllowsOnlyTheConfiguredOrigins()
    {
        using var configured = factory.WithWebHostBuilder(b => b.UseSetting("AllowedOrigins:0", "https://agents.example.test"));
        var client = configured.CreateClient();

        var allowed = await Preflight(client, "https://agents.example.test");
        var refused = await Preflight(client, "https://evil.example.test");

        allowed.Headers.GetValues("Access-Control-Allow-Origin").Should().Equal("https://agents.example.test");
        refused.Headers.Contains("Access-Control-Allow-Origin").Should().BeFalse();
    }

    private static Task<HttpResponseMessage> Preflight(HttpClient client, string origin)
    {
        var request = new HttpRequestMessage(HttpMethod.Options, "/api/alerts");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "GET");
        return client.SendAsync(request);
    }
}
