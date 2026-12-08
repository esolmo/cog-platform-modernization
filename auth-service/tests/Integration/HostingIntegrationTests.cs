using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using AuthService.Data;
using AuthService.Entities;
using AuthService.Models.Requests;
using AuthService.Services;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AuthService.Tests.Integration;

/// <summary>
/// Startup options (proxy headers, Development), the password-change route, and the
/// duplicate-role race, against the real pipeline and SQL Server.
/// </summary>
[Collection("Auth Integration")]
public class HostingIntegrationTests(AuthApiFactory factory) : IAsyncLifetime
{
    private const string Password = "P@ssw0rd1";

    public async Task InitializeAsync() => await factory.ResetDatabaseAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private static Task<HttpResponseMessage> LoginFrom(HttpClient client, string? forwardedFor, string loginName = "nobody", string password = "Whatever1A")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login") { Content = JsonContent.Create(new { loginName, password }) };
        if (forwardedFor is not null) request.Headers.Add("X-Forwarded-For", forwardedFor);
        return client.SendAsync(request);
    }

    // ── Client IP and the per-IP login limit ────────────────────────────────────

    [Fact]
    public async Task Behind_a_trusted_proxy_each_forwarded_client_gets_its_own_login_limit()
    {
        using var proxied = factory.WithWebHostBuilder(b => b
            .UseSetting("Security:TrustForwardedHeaders", "true")
            .UseSetting("Security:LoginRateLimit:PermitLimit", "1"));
        var client = proxied.CreateClient();

        (await LoginFrom(client, "203.0.113.10")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await LoginFrom(client, "203.0.113.10")).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        (await LoginFrom(client, "203.0.113.20")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Without_a_trusted_proxy_a_forged_forwarded_header_does_not_buy_a_fresh_limit()
    {
        using var direct = factory.WithWebHostBuilder(b => b.UseSetting("Security:LoginRateLimit:PermitLimit", "1"));
        var client = direct.CreateClient();

        (await LoginFrom(client, "203.0.113.10")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await LoginFrom(client, "203.0.113.99")).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    // ── Development ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task Development_serves_the_api_description_with_the_bearer_scheme()
    {
        using var development = factory.WithWebHostBuilder(b => b.UseEnvironment("Development"));
        var client = development.CreateClient();

        var response = await client.GetAsync("/swagger/v1/swagger.json");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var document = await response.Content.ReadAsStringAsync();
        document.Should().Contain("COG Auth Service API").And.Contain("\"bearer\"").And.Contain("/api/auth/login");
        // Startup applied the migrations to the database it was given; the service still answers.
        (await client.GetAsync("/health/live")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Outside_development_there_is_no_api_description()
    {
        (await factory.CreateClient().GetAsync("/swagger/v1/swagger.json")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // ── PUT /api/users/{id}/password ────────────────────────────────────────────

    private async Task<(HttpClient Client, int UserId)> SignedInAsync(string loginName)
    {
        await factory.SeedUserAsync(loginName, Password, UserType.Agent, roleName: RoleNames.Agent);
        var login = await factory.CreateClient().PostAsJsonAsync("/api/auth/login", new { loginName, password = Password });
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        var tokens = (await login.Content.ReadFromJsonAsync<TokenBody>())!;
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        return (client, tokens.UserId);
    }

    [Fact]
    public async Task A_user_changes_their_own_password_and_only_the_new_one_works()
    {
        var (client, userId) = await SignedInAsync("changer");

        var response = await client.PutAsJsonAsync($"/api/users/{userId}/password",
            new { currentPassword = Password, newPassword = "N3w-Secret" });

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var anonymous = factory.CreateClient();
        (await anonymous.PostAsJsonAsync("/api/auth/login", new { loginName = "changer", password = Password }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.PostAsJsonAsync("/api/auth/login", new { loginName = "changer", password = "N3w-Secret" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData(Password, "weak", HttpStatusCode.BadRequest)]           // validator: too short, no upper case or digit
    [InlineData(Password, Password, HttpStatusCode.BadRequest)]         // validator: must differ
    [InlineData("Wr0ng-Current", "N3w-Secret", HttpStatusCode.BadRequest)] // service: current password is wrong
    public async Task A_bad_password_change_is_rejected(string current, string next, HttpStatusCode expected)
    {
        var (client, userId) = await SignedInAsync($"changer{Guid.NewGuid():N}"[..20]);

        var response = await client.PutAsJsonAsync($"/api/users/{userId}/password", new { currentPassword = current, newPassword = next });

        response.StatusCode.Should().Be(expected);
    }

    [Fact]
    public async Task Changing_another_users_password_is_forbidden()
    {
        var (client, userId) = await SignedInAsync("changer2");

        var response = await client.PutAsJsonAsync($"/api/users/{userId + 1000}/password",
            new { currentPassword = Password, newPassword = "N3w-Secret" });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // ── Duplicate role names: the unique index settles a race ────────────────────

    /// <summary>Creates the same role from another connection just before this save, like a concurrent request.</summary>
    private sealed class ConcurrentCreate(string connectionString, string roleName) : SaveChangesInterceptor
    {
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
        {
            await using var other = new AuthDbContext(new DbContextOptionsBuilder<AuthDbContext>().UseSqlServer(connectionString).Options);
            other.Roles.Add(new Role { Name = roleName, CreatedBy = "other-request" });
            await other.SaveChangesAsync(ct);
            return result;
        }
    }

    [Fact]
    public async Task A_role_created_concurrently_with_the_same_name_is_a_duplicate_not_a_500()
    {
        string connectionString;
        using (var scope = factory.Services.CreateScope())
            connectionString = scope.ServiceProvider.GetRequiredService<AuthDbContext>().Database.GetConnectionString()!;
        await using var db = new AuthDbContext(new DbContextOptionsBuilder<AuthDbContext>()
            .UseSqlServer(connectionString).AddInterceptors(new ConcurrentCreate(connectionString, "Racer")).Options);

        var result = await new RoleService(db, NullLogger<RoleService>.Instance)
            .CreateRoleAsync(new CreateRoleRequest { Name = "Racer" }, "boss", default);

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("DUPLICATE_ROLE");
        await using var check = new AuthDbContext(new DbContextOptionsBuilder<AuthDbContext>().UseSqlServer(connectionString).Options);
        (await check.Roles.Where(r => r.Name == "Racer").Select(r => r.CreatedBy).ToListAsync()).Should().Equal("other-request");
    }

    private sealed record TokenBody(string AccessToken, int UserId);
}
