using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using AuthService.Data;
using AuthService.Entities;
using Cog.ServiceDefaults.Security;
using FluentAssertions;
using AuthService.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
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
        var service = ClientWithToken(ServiceToken("AdminService"));
        service.DefaultRequestHeaders.Add(ActingUser.HeaderName, "alice");

        var response = await service.PostAsJsonAsync("/api/roles", new { name = "Exporter", permissionIds = new[] { 14, 15 } });

        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        (await InDbAsync(db => db.Roles.Where(r => r.Name == "Exporter").Select(r => r.CreatedBy).SingleAsync()))
            .Should().Be("alice via AdminService");
    }

    [Fact]
    public async Task Search_and_permissions_list_work_for_service_callers()
    {
        await factory.SeedUserAsync("searchable-user", Password, UserType.Employee);
        var service = ClientWithToken(ServiceToken("AdminService"));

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

    [Fact]
    public async Task Untrusted_service_cannot_manage_users_or_roles()
    {
        // Every service can mint a service token; only AdminService/AccountsService may administer.
        var casino = ClientWithToken(ServiceToken("CasinoService"));

        (await casino.PutAsJsonAsync("/api/users/1", new { isActive = true, roleIds = new[] { 5 } }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await casino.GetAsync("/api/roles")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await casino.PostAsJsonAsync("/api/users", new { loginName = "x123", password = "P@ssw0rd1", roleNames = new[] { "Admin" } }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Role_update_without_permission_list_is_rejected_and_keeps_permissions()
    {
        var admin = await AdminClientAsync();
        var linesManagerId = await InDbAsync(db => db.Roles.Where(r => r.Name == RoleNames.LinesManager).Select(r => r.Id).SingleAsync());
        var before = await InDbAsync(db => db.RolePermissions.CountAsync(rp => rp.RoleId == linesManagerId));

        var response = await admin.PutAsJsonAsync($"/api/roles/{linesManagerId}", new { description = "only the text", isActive = true });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await InDbAsync(db => db.RolePermissions.CountAsync(rp => rp.RoleId == linesManagerId))).Should().Be(before).And.BeGreaterThan(0);
    }

    [Fact]
    public async Task Master_agent_sees_only_logins_it_created()
    {
        await factory.SeedUserAsync("master1", Password, UserType.Agent, roleName: RoleNames.MasterAgent);
        await factory.SeedUserAsync("stranger", Password, UserType.Agent);
        var master = ClientWithToken(await LoginAsync("master1"));
        var created = await master.PostAsJsonAsync("/api/users",
            new { loginName = "own-agent", password = Password, userType = "Agent", roleNames = new[] { RoleNames.Agent } });
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var strangerId = await InDbAsync(db => db.Users.Where(u => u.LoginName == "stranger").Select(u => u.Id).SingleAsync());

        var list = await master.GetFromJsonAsync<Page>("/api/users");

        list!.Items.Select(u => u.LoginName).Should().Equal("own-agent");
        (await master.GetAsync($"/api/users/{strangerId}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Two_admins_demoting_each_other_at_once_leave_one_admin()
    {
        await factory.SeedUserAsync("root", Password, UserType.Employee, roleName: RoleNames.Admin);
        await factory.SeedUserAsync("root2", Password, UserType.Employee, roleName: RoleNames.Admin);
        // Only these two count: deactivate the seeded "admin".
        await InDbAsync(db => db.Users.Where(u => u.LoginName != "root" && u.LoginName != "root2")
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.IsActive, false)));
        var ids = await InDbAsync(db => db.Users.Where(u => u.LoginName == "root" || u.LoginName == "root2")
            .ToDictionaryAsync(u => u.LoginName, u => u.Id));
        var root = ClientWithToken(await LoginAsync("root"));
        var root2 = ClientWithToken(await LoginAsync("root2"));

        var responses = await Task.WhenAll(
            root.PutAsJsonAsync($"/api/users/{ids["root2"]}", new { isActive = true, roleIds = Array.Empty<int>() }),
            root2.PutAsJsonAsync($"/api/users/{ids["root"]}", new { isActive = true, roleIds = Array.Empty<int>() }));

        responses.Select(r => r.StatusCode).Should().BeEquivalentTo([HttpStatusCode.OK, HttpStatusCode.Conflict]);
        (await InDbAsync(db => db.UserRoles.CountAsync(ur => ur.Role.Name == RoleNames.Admin && ur.User.IsActive)))
            .Should().Be(1);
    }

    // ── Phase 4b: staff roles that only admin-service had ────────────────────────

    [Fact]
    public async Task StaffRoles_exist_with_their_permissions_and_reach_the_token()
    {
        var roles = await InDbAsync(db => db.Roles.Where(r => r.CreatedBy == StaffRoles.CreatedBy)
            .Select(r => new { r.Name, r.IsActive, r.IsSystemRole, Permissions = r.RolePermissions.Select(rp => rp.Permission.Name).ToList() })
            .ToListAsync());

        roles.Select(r => r.Name).Should().BeEquivalentTo(StaffRoles.Roles.Select(r => r.Name));
        roles.Should().OnlyContain(r => r.IsActive && !r.IsSystemRole);
        foreach (var (name, _, permissions) in StaffRoles.Roles)
            roles.Single(r => r.Name == name).Permissions.Should().BeEquivalentTo(permissions, name);

        await factory.SeedUserAsync("writer", Password, UserType.Employee, roleName: "TicketWriter");
        var token = new JwtSecurityTokenHandler().ReadJwtToken(await LoginAsync("writer"));
        token.Claims.Where(c => c.Type == "permission").Select(c => c.Value)
            .Should().BeEquivalentTo(["Wagers.Create", "Wagers.Read", "Lines.Read", "Accounts.Read"]);
    }

    [Fact]
    public async Task StaffRoles_keeps_a_role_that_already_exists()
    {
        await InDbAsync(async db =>
        {
            await db.GetService<IMigrator>().MigrateAsync("20261205045554_UserProfileAndSystemRoles");
            db.Roles.Add(new Role { Name = "Cashier", Description = "made by an administrator", CreatedBy = "alice" });
            await db.SaveChangesAsync();
            await db.Database.MigrateAsync();
            return 0;
        });

        var cashier = await InDbAsync(db => db.Roles.Include(r => r.RolePermissions).SingleAsync(r => r.Name == "Cashier"));
        cashier.CreatedBy.Should().Be("alice");
        cashier.RolePermissions.Should().BeEmpty();
    }

    [Fact]
    public async Task StaffRoles_rollback_refuses_while_users_hold_them()
    {
        await factory.SeedUserAsync("cashier1", Password, UserType.Employee, roleName: "Cashier");

        var act = () => InDbAsync(async db =>
        {
            await db.GetService<IMigrator>().MigrateAsync("20261205045554_UserProfileAndSystemRoles");
            return 0;
        });

        (await act.Should().ThrowAsync<Microsoft.Data.SqlClient.SqlException>()).Which.Number.Should().Be(50030);
        (await InDbAsync(db => db.Roles.AnyAsync(r => r.Name == "Cashier"))).Should().BeTrue();
    }

    [Fact]
    public async Task Trusted_service_sets_roles_only_and_the_profile_stays()
    {
        await factory.SeedUserAsync("dana", Password, UserType.Employee, roleName: "Cashier");
        var id = await InDbAsync(db => db.Users.Where(u => u.LoginName == "dana").Select(u => u.Id).SingleAsync());
        await InDbAsync(db => db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.FirstName, "Dana")));
        var readOnlyId = await InDbAsync(db => db.Roles.Where(r => r.Name == "ReadOnly").Select(r => r.Id).SingleAsync());
        var service = ClientWithToken(ServiceToken("AdminService"));

        var response = await service.PutAsJsonAsync($"/api/users/{id}/roles", new { roleIds = new[] { readOnlyId } });

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var user = await InDbAsync(db => db.Users.Include(u => u.UserRoles).ThenInclude(ur => ur.Role).SingleAsync(u => u.Id == id));
        user.UserRoles.Select(ur => ur.Role.Name).Should().Equal("ReadOnly");
        user.FirstName.Should().Be("Dana");
    }

    [Fact]
    public async Task Set_roles_without_a_role_list_is_rejected()
    {
        var admin = await AdminClientAsync();

        var response = await admin.PutAsJsonAsync("/api/users/1/roles", new { });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task User_list_filtered_to_staff_leaves_out_agents()
    {
        var admin = await AdminClientAsync();
        await factory.SeedUserAsync("some-agent", Password, UserType.Agent);

        var list = await admin.GetFromJsonAsync<Page>("/api/users?userType=Employee&pageSize=100");

        list!.Items.Select(u => u.LoginName).Should().Contain("root").And.NotContain("some-agent");
    }

    private sealed record Tokens(string AccessToken, string RefreshToken);
    private sealed record RoleDto(int Id, string Name);
    private sealed record PermissionDto(int Id, string Name, string Category);
    private sealed record UserDto(int Id, string LoginName);
    private sealed record Page(List<UserDto> Items);
}
