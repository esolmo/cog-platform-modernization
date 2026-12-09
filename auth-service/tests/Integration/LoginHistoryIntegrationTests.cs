using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using AuthService.Data;
using AuthService.Entities;
using Cog.ServiceDefaults.Security;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AuthService.Tests.Integration;

/// <summary>The login-history grouping on a real SQL Server, and who may read it.</summary>
[Collection("Auth Integration")]
public class LoginHistoryIntegrationTests(AuthApiFactory factory) : IAsyncLifetime
{
    public async Task InitializeAsync() => await factory.ResetDatabaseAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private HttpClient ServiceClient(string serviceName)
    {
        var client = factory.CreateClient();
        var token = new ServiceTokenProvider(new CogJwtOptions(),
            Encoding.UTF8.GetBytes(JwtSigningKeyGuard.DevelopmentSigningKey), serviceName, TimeProvider.System).GetToken();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private sealed record Row(int CustomerId, string IpAddress, int Logins, DateTime FirstAt, DateTime LastAt);

    [Fact]
    public async Task Customer_ips_are_grouped_per_customer_and_address_for_accounts_service_only()
    {
        var now = DateTime.UtcNow;
        await factory.SeedUserAsync("player11", "P@ssw0rd1", UserType.Customer);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
            var userId = db.Users.Single(u => u.LoginName == "player11").Id;
            LoginRecord At(int customer, string ip, DateTime at) =>
                new() { UserId = userId, UserType = UserType.Customer, DomainEntityId = customer, IpAddress = ip, LoggedInAt = at };
            db.LoginRecords.AddRange(
                At(11, "10.0.0.1", now.AddHours(-5)), At(11, "10.0.0.1", now.AddHours(-1)),
                At(12, "10.0.0.1", now.AddHours(-2)), At(11, "10.0.0.1", now.AddDays(-40)));
            await db.SaveChangesAsync();
        }
        var request = new { customerIds = new[] { 11, 12 }, since = DateTimeOffset.UtcNow.AddDays(-7) };

        var response = await ServiceClient("AccountsService").PostAsJsonAsync("/api/login-history/customer-ips", request);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var rows = (await response.Content.ReadFromJsonAsync<List<Row>>())!.OrderBy(r => r.CustomerId).ToList();
        rows.Select(r => (r.CustomerId, r.IpAddress, r.Logins)).Should().Equal((11, "10.0.0.1", 2), (12, "10.0.0.1", 1));
        rows[0].LastAt.Should().BeCloseTo(now.AddHours(-1), TimeSpan.FromSeconds(1));
        (await ServiceClient("CasinoService").PostAsJsonAsync("/api/login-history/customer-ips", request))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await factory.CreateClient().PostAsJsonAsync("/api/login-history/customer-ips", request))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
