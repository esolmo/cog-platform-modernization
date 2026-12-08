using System.Net;
using System.Net.Http.Json;
using AuthService.Data;
using AuthService.Entities;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AuthService.Tests.Integration;

/// <summary>
/// The published <c>admin</c> login exists only in Development: no migration creates it,
/// Development start-up does, and start-up elsewhere deactivates one that kept the published password.
/// </summary>
[Collection("Auth Integration")]
public class AdminSeedingIntegrationTests(AuthApiFactory factory) : IAsyncLifetime
{
    public async Task InitializeAsync() => await factory.ResetDatabaseAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private string ConnectionString()
    {
        using var scope = factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<AuthDbContext>().Database.GetConnectionString()!;
    }

    private AuthDbContext NewContext(params IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<AuthDbContext>().UseSqlServer(ConnectionString()).AddInterceptors(interceptors).Options);

    private Task<HttpResponseMessage> LoginAsAdmin(string password = AdminSeeding.DevelopmentPassword) =>
        factory.CreateClient().PostAsJsonAsync("/api/auth/login", new { loginName = AdminSeeding.DevelopmentLoginName, password });

    /// <summary>The old SeedAdminUser migration's row: admin / Admin123!, Admin role.</summary>
    private async Task<int> SeedPublishedAdminAsync(string password = AdminSeeding.DevelopmentPassword)
    {
        await using var db = NewContext();
        var role = await db.Roles.SingleAsync(r => r.Name == RoleNames.Admin);
        var admin = new ApplicationUser
        {
            LoginName = AdminSeeding.DevelopmentLoginName,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(password, workFactor: 4),
            UserType = UserType.Employee,
            CreatedBy = "seed",
        };
        admin.UserRoles.Add(new UserRole { Role = role, AssignedBy = "seed" });
        db.Users.Add(admin);
        await db.SaveChangesAsync();
        return admin.Id;
    }

    [Fact]
    public async Task The_migrations_no_longer_create_the_admin_login()
    {
        await using var db = NewContext();

        (await db.Users.AnyAsync(u => u.LoginName == AdminSeeding.DevelopmentLoginName)).Should().BeFalse();
    }

    [Fact]
    public async Task Development_start_up_creates_the_admin_login_with_the_admin_role()
    {
        using var development = factory.WithWebHostBuilder(b => b.UseEnvironment("Development"));
        development.CreateClient(); // starts the host: migrations, then the development admin

        (await LoginAsAdmin()).StatusCode.Should().Be(HttpStatusCode.OK);
        await using var db = NewContext();
        (await db.UserRoles.Where(ur => ur.User.LoginName == AdminSeeding.DevelopmentLoginName).Select(ur => ur.Role.Name).ToListAsync())
            .Should().Equal(RoleNames.Admin);
    }

    [Fact]
    public async Task Ensure_creates_the_login_once()
    {
        await using var db = NewContext();

        (await AdminSeeding.EnsureDevelopmentAdminAsync(db, NullLogger.Instance)).Should().BeTrue();
        (await AdminSeeding.EnsureDevelopmentAdminAsync(db, NullLogger.Instance)).Should().BeFalse();

        (await db.Users.CountAsync(u => u.LoginName == AdminSeeding.DevelopmentLoginName)).Should().Be(1);
    }

    [Fact]
    public async Task Ensure_leaves_an_existing_admin_and_its_password_alone()
    {
        await SeedPublishedAdminAsync("Changed-Pa55");
        await using var db = NewContext();

        (await AdminSeeding.EnsureDevelopmentAdminAsync(db, NullLogger.Instance)).Should().BeFalse();

        (await LoginAsAdmin("Changed-Pa55")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Ensure_does_nothing_without_an_admin_role()
    {
        await using (var setup = NewContext())
            await setup.Roles.Where(r => r.Name == RoleNames.Admin)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.Name, "NotAdmin"));
        await using var db = NewContext();

        (await AdminSeeding.EnsureDevelopmentAdminAsync(db, NullLogger.Instance)).Should().BeFalse();

        (await db.Users.AnyAsync(u => u.LoginName == AdminSeeding.DevelopmentLoginName)).Should().BeFalse();
    }

    /// <summary>Creates the admin login from another connection just before this save, like a second instance.</summary>
    private sealed class ConcurrentAdmin(AdminSeedingIntegrationTests test) : SaveChangesInterceptor
    {
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
        {
            await test.SeedPublishedAdminAsync();
            return result;
        }
    }

    [Fact]
    public async Task Ensure_lets_a_concurrent_instance_win_the_login_name()
    {
        await using var db = NewContext(new ConcurrentAdmin(this));

        (await AdminSeeding.EnsureDevelopmentAdminAsync(db, NullLogger.Instance)).Should().BeFalse();

        await using var check = NewContext();
        (await check.Users.CountAsync(u => u.LoginName == AdminSeeding.DevelopmentLoginName)).Should().Be(1);
    }

    /// <summary>Fails every save, as an unrelated database error would.</summary>
    private sealed class FailingSave : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default) =>
            throw new DbUpdateException("database refused the insert");
    }

    [Fact]
    public async Task Ensure_rethrows_a_save_error_that_is_not_a_concurrent_create()
    {
        await using var db = NewContext(new FailingSave());

        var ensure = () => AdminSeeding.EnsureDevelopmentAdminAsync(db, NullLogger.Instance);

        await ensure.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task Start_up_outside_development_deactivates_the_published_admin_and_ends_its_sessions()
    {
        var adminId = await SeedPublishedAdminAsync();
        (await LoginAsAdmin()).StatusCode.Should().Be(HttpStatusCode.OK); // a session to end

        // A new host in the tests' own environment (Testing): any environment but Development.
        using var restarted = factory.WithWebHostBuilder(_ => { });
        restarted.CreateClient(); // starts the host

        (await LoginAsAdmin()).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        await using var db = NewContext();
        (await db.Users.Where(u => u.Id == adminId).Select(u => u.IsActive).SingleAsync()).Should().BeFalse();
        (await db.RefreshTokens.Where(t => t.UserId == adminId).AllAsync(t => t.IsRevoked)).Should().BeTrue();
    }

    [Fact]
    public async Task Retire_keeps_an_admin_whose_password_was_changed()
    {
        await SeedPublishedAdminAsync("Changed-Pa55");
        await using var db = NewContext();

        (await AdminSeeding.RetirePublishedAdminAsync(db, NullLogger.Instance)).Should().BeFalse();

        (await LoginAsAdmin("Changed-Pa55")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Retire_does_nothing_without_an_admin_login()
    {
        await using var db = NewContext();

        (await AdminSeeding.RetirePublishedAdminAsync(db, NullLogger.Instance)).Should().BeFalse();
    }

    // ── Bootstrap administrator (outside Development) ───────────────────────────

    private const string BootstrapPassword = "Strong-Bootstrap-Pa55";

    [Fact]
    public async Task Start_up_outside_development_creates_the_configured_bootstrap_administrator()
    {
        using var configured = factory.WithWebHostBuilder(b => b
            .UseSetting("BootstrapAdmin:LoginName", "ops-admin")
            .UseSetting("BootstrapAdmin:Password", BootstrapPassword));
        configured.CreateClient(); // starts the host

        var login = await factory.CreateClient().PostAsJsonAsync("/api/auth/login", new { loginName = "ops-admin", password = BootstrapPassword });
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        await using var db = NewContext();
        (await db.UserRoles.Where(ur => ur.User.LoginName == "ops-admin").Select(ur => ur.Role.Name).ToListAsync())
            .Should().Equal(RoleNames.Admin);
    }

    [Fact]
    public async Task Start_up_retires_the_published_admin_and_then_bootstraps_a_new_one()
    {
        await SeedPublishedAdminAsync();
        using var configured = factory.WithWebHostBuilder(b => b
            .UseSetting("BootstrapAdmin:LoginName", "ops-admin")
            .UseSetting("BootstrapAdmin:Password", BootstrapPassword));
        configured.CreateClient();

        (await LoginAsAdmin()).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await factory.CreateClient().PostAsJsonAsync("/api/auth/login", new { loginName = "ops-admin", password = BootstrapPassword }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData(null, BootstrapPassword)]
    [InlineData("  ", BootstrapPassword)]
    [InlineData("ops-admin", null)]
    [InlineData("ops-admin", "Short-Pa55")]                     // under 12 characters
    [InlineData("ops-admin", AdminSeeding.DevelopmentPassword)] // the published one
    public async Task Bootstrap_needs_a_login_name_and_a_strong_password(string? loginName, string? password)
    {
        await using var db = NewContext();

        (await AdminSeeding.BootstrapAdminAsync(db, loginName, password, NullLogger.Instance)).Should().BeFalse();

        (await db.Users.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task Bootstrap_does_nothing_while_an_active_administrator_exists()
    {
        await SeedPublishedAdminAsync("Changed-Pa55");
        await using var db = NewContext();

        (await AdminSeeding.BootstrapAdminAsync(db, "ops-admin", BootstrapPassword, NullLogger.Instance)).Should().BeFalse();

        (await db.Users.AnyAsync(u => u.LoginName == "ops-admin")).Should().BeFalse();
    }

    [Fact]
    public async Task Bootstrap_does_not_take_over_an_existing_login_name()
    {
        await factory.SeedUserAsync("ops-admin", "An0ther-Password", UserType.Agent);
        await using var db = NewContext();

        (await AdminSeeding.BootstrapAdminAsync(db, " ops-admin ", BootstrapPassword, NullLogger.Instance)).Should().BeFalse();

        (await db.UserRoles.AnyAsync(ur => ur.User.LoginName == "ops-admin" && ur.Role.Name == RoleNames.Admin)).Should().BeFalse();
    }
}
