using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using AuthService.Data;
using AuthService.Entities;
using Cog.ServiceDefaults.Security;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AuthService.Tests.Integration;

/// <summary>
/// The user and role management API that admin-service will front (finding #20, phase 4),
/// against real SQL Server: migrations, query translation, and the effect on issued tokens.
/// </summary>
[Collection("Auth Integration")]
public class UserAndRoleManagementIntegrationTests(AuthApiFactory factory) : IAsyncLifetime
{
    private const string Password = "P@ssw0rd1";

    public async Task InitializeAsync() => await factory.ResetDatabaseAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<string> LoginAsync(string loginName, string password = Password)
    {
        var response = await factory.CreateClient().PostAsJsonAsync("/api/auth/login", new { loginName, password });
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<Tokens>())!.AccessToken;
    }

    private HttpClient ClientWithToken(string accessToken)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    private async Task<HttpClient> AdminClientAsync()
    {
        await factory.SeedUserAsync("root", Password, UserType.Employee, roleName: RoleNames.Admin);
        return ClientWithToken(await LoginAsync("root"));
    }

    private static string ServiceToken(string serviceName) =>
        new ServiceTokenProvider(new CogJwtOptions(),
            Encoding.UTF8.GetBytes(JwtSigningKeyGuard.DevelopmentSigningKey), serviceName, TimeProvider.System).GetToken();

    private async Task<T> InDbAsync<T>(Func<AuthDbContext, Task<T>> query)
    {
        using var scope = factory.Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<AuthDbContext>());
    }

    private static IEnumerable<string> RoleClaims(string accessToken) =>
        new JwtSecurityTokenHandler().ReadJwtToken(accessToken).Claims
            .Where(c => c.Type is "role" or System.Security.Claims.ClaimTypes.Role).Select(c => c.Value);

    [Fact]
    public async Task Role_change_made_through_update_is_in_the_next_token()
    {
        var admin = await AdminClientAsync();
        await factory.SeedUserAsync("bob", Password, UserType.Employee, roleName: RoleNames.ReportsViewer);
        var bobId = await InDbAsync(db => db.Users.Where(u => u.LoginName == "bob").Select(u => u.Id).SingleAsync());
        var linesManagerId = await InDbAsync(db => db.Roles.Where(r => r.Name == RoleNames.LinesManager).Select(r => r.Id).SingleAsync());

        var update = await admin.PutAsJsonAsync($"/api/users/{bobId}", new
        {
            email = "bob@example.com", firstName = "Bob", lastName = "Smith", isActive = true, roleIds = new[] { linesManagerId }
        });

        update.StatusCode.Should().Be(HttpStatusCode.OK, await update.Content.ReadAsStringAsync());
        RoleClaims(await LoginAsync("bob")).Should().Equal(RoleNames.LinesManager);
    }

    [Fact]
    public async Task Deactivated_role_is_left_out_of_the_token()
    {
        var admin = await AdminClientAsync();
        var created = await admin.PostAsJsonAsync("/api/roles", new { name = "Auditor", description = "Audits", permissionIds = new[] { 14 } });
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var auditorId = (await created.Content.ReadFromJsonAsync<RoleDto>())!.Id;

        await factory.SeedUserAsync("carol", Password, UserType.Employee, roleName: "Auditor");
        RoleClaims(await LoginAsync("carol")).Should().Contain("Auditor");

        var deactivate = await admin.PutAsJsonAsync($"/api/roles/{auditorId}", new { description = "Audits", isActive = false, permissionIds = new[] { 14 } });
        deactivate.StatusCode.Should().Be(HttpStatusCode.OK);

        RoleClaims(await LoginAsync("carol")).Should().NotContain("Auditor");
        (await admin.DeleteAsync($"/api/roles/{auditorId}")).StatusCode.Should().Be(HttpStatusCode.Conflict); // still held
    }

    [Fact]
    public async Task Last_admin_cannot_be_deactivated()
    {
        var admin = await AdminClientAsync();
        var rootId = await InDbAsync(db => db.Users.Where(u => u.LoginName == "root").Select(u => u.Id).SingleAsync());
        // The SeedAdminUser migration adds another admin; take it out so "root" is the last one.
        await InDbAsync(db => db.Users.Where(u => u.Id != rootId).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsActive, false)));

        var response = await admin.DeleteAsync($"/api/users/{rootId}");

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Reset_password_lets_the_user_log_in_with_the_new_one()
    {
        var admin = await AdminClientAsync();
        await factory.SeedUserAsync("dave", Password, UserType.Employee);
        var daveId = await InDbAsync(db => db.Users.Where(u => u.LoginName == "dave").Select(u => u.Id).SingleAsync());

        var reset = await admin.PostAsJsonAsync($"/api/users/{daveId}/reset-password", new { newPassword = "Brand3NewPass" });

        reset.StatusCode.Should().Be(HttpStatusCode.NoContent);
        await LoginAsync("dave", "Brand3NewPass");
    }

    [Fact]
    public async Task Service_token_with_acting_user_is_audited_as_that_person()
    {
        var service = ClientWithToken(ServiceToken("admin-service"));
        service.DefaultRequestHeaders.Add(ActingUser.HeaderName, "alice");

        var response = await service.PostAsJsonAsync("/api/roles", new { name = "Exporter", permissionIds = new[] { 14, 15 } });

        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        (await InDbAsync(db => db.Roles.Where(r => r.Name == "Exporter").Select(r => r.CreatedBy).SingleAsync()))
            .Should().Be("alice via admin-service");
    }

    [Fact]
    public async Task Search_and_permissions_list_work_for_service_callers()
    {
        await factory.SeedUserAsync("searchable-user", Password, UserType.Employee);
        var service = ClientWithToken(ServiceToken("admin-service"));

        var users = await service.GetFromJsonAsync<Page>("/api/users?search=searchable");
        var permissions = await service.GetFromJsonAsync<List<PermissionDto>>("/api/permissions");

        users!.Items.Select(u => u.LoginName).Should().Equal("searchable-user");
        permissions!.Should().HaveCount(20);
    }

    [Theory]
    [InlineData("GET", "/api/roles")]
    [InlineData("GET", "/api/permissions")]
    [InlineData("PUT", "/api/users/1")]
    [InlineData("POST", "/api/users/1/reset-password")]
    public async Task Non_admin_users_are_forbidden(string method, string path)
    {
        await factory.SeedUserAsync("agent", Password, UserType.Agent, roleName: RoleNames.MasterAgent);
        var client = ClientWithToken(await LoginAsync("agent"));

        var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path)
        {
            Content = method == "GET" ? null : JsonContent.Create(new { newPassword = "Whatever123", isActive = true })
        });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private sealed record Tokens(string AccessToken, string RefreshToken);
    private sealed record RoleDto(int Id, string Name);
    private sealed record PermissionDto(int Id, string Name, string Category);
    private sealed record UserDto(int Id, string LoginName);
    private sealed record Page(List<UserDto> Items);
}
