using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using AdminService.Data;
using AdminService.Migrations;
using AdminService.Services.AuthService;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Testcontainers.MsSql;
using Xunit;

namespace AdminService.Tests.Integration;

[Collection("Admin Integration")]
public class AdminIntegrationTests : IAsyncLifetime
{
    private readonly AdminApiFactory _factory;
    private HttpClient _client = null!;

    public AdminIntegrationTests(AdminApiFactory factory)
    {
        _factory = factory;
    }

    public async Task InitializeAsync()
    {
        _factory.Auth.Reset();
        _client = _factory.CreateClient();
        await _factory.ResetDatabaseAsync();
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", _factory.GenerateTestJwt());
    }

    public Task DisposeAsync() => Task.CompletedTask;

    // ── Users and roles: auth-service through the facade (finding #20, phase 4b) ──

    [Fact]
    public async Task GetUsers_ListsAuthServiceStaff_WithServiceTokenAndActingUser()
    {
        _factory.Auth.AddUser("alice", roles: ["Cashier"]);

        var response = await _client.GetAsync("/api/users?search=ali");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var page = await response.Content.ReadFromJsonAsync<UserPage>();
        page!.Items.Single().Should().BeEquivalentTo(new { Username = "alice", Roles = new[] { "Cashier" } });

        var call = _factory.Auth.Calls.Single();
        call.PathAndQuery.Should().Contain("userType=Employee").And.Contain("search=ali");
        call.ActingUser.Should().Be("testadmin");
        var serviceToken = new JwtSecurityTokenHandler().ReadJwtToken(call.BearerToken);
        serviceToken.Claims.Should().Contain(c => c.Type == "user_type" && c.Value == "Service");
    }

    [Fact]
    public async Task CreateUser_CreatesItInAuthService_AndAuditsWithTheCallersAuthId()
    {
        var response = await _client.PostAsJsonAsync("/api/users", new
        {
            Username = "newadmin",
            Email = "newadmin@cog.test",
            Password = "Adm!n_P@ss1",
            FirstName = "New",
            LastName = "Admin",
            MaxAccessLevel = "Manager",
            RoleIds = new[] { 13 }
        });

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = (await response.Content.ReadFromJsonAsync<UserSummary>())!;
        _factory.Auth.Users.Should().ContainKey(created.Id);
        _factory.Auth.Calls.Single().Body.Should().Contain("\"userType\":\"Employee\"").And.Contain("\"maxLevel\":\"Manager\"");

        // No ApplicationUsers row exists for the caller (auth id 1): the audit FK is gone.
        var audit = await _factory.InDbAsync(db => db.AuditLogs.SingleAsync(a => a.Action == "user.create"));
        (audit.UserId, audit.Username, audit.EntityId).Should().Be((1, "testadmin", created.Id.ToString()));
    }

    [Fact]
    public async Task CreateUser_DuplicateLogin_Returns409()
    {
        _factory.Auth.AddUser("dupuser");

        var response = await _client.PostAsJsonAsync("/api/users", new
        {
            Username = "dupuser", Email = "dup2@cog.test", Password = "Adm!n_P@ss1",
            FirstName = "Dup", LastName = "User", MaxAccessLevel = "Standard", RoleIds = Array.Empty<int>()
        });

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await response.Content.ReadAsStringAsync()).Should().Contain("DUPLICATE_LOGIN");
    }

    [Fact]
    public async Task GetUser_UnknownId_Returns404()
    {
        var response = await _client.GetAsync("/api/users/99999");
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task UpdateUser_ReplacesTheProfileInAuthService()
    {
        var id = _factory.Auth.AddUser("updateme");

        var response = await _client.PutAsJsonAsync($"/api/users/{id}", new
        {
            Email = "updateme@cog.test", FirstName = "Updated", LastName = "Name",
            MaxAccessLevel = "Supervisor", IsActive = false, RoleIds = new[] { 13 }
        });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        _factory.Auth.Users[id].Should().BeEquivalentTo(new { FirstName = "Updated", IsActive = false, MaxLevel = "Supervisor" });
    }

    [Fact]
    public async Task GetRoles_AreAuthServicesRoles()
    {
        var response = await _client.GetAsync("/api/roles");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var roles = await response.Content.ReadFromJsonAsync<List<RoleSummary>>();
        roles!.Select(r => r.Name).Should().Equal("Admin", "Cashier");
    }

    [Fact]
    public async Task AssignRoles_ChangesOnlyTheRoles()
    {
        var id = _factory.Auth.AddUser("roleme");
        _factory.Auth.Users[id].FirstName = "Kept";

        var response = await _client.PutAsJsonAsync($"/api/users/{id}/roles", new { RoleIds = new[] { 13 } });

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        _factory.Auth.Users[id].Roles.Should().Equal("Cashier");
        _factory.Auth.Users[id].FirstName.Should().Be("Kept");
        _factory.Auth.Calls.Should().Contain(c => c.Method == HttpMethod.Put && c.PathAndQuery == $"/api/users/{id}/roles");
    }

    [Fact]
    public async Task UserManager_WhoIsNotAdmin_CannotGrantTheAdminRole()
    {
        var id = _factory.Auth.AddUser("helpdesk-target");
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            _factory.GenerateTestJwt(role: "HelpDesk", permissions: ["Users.Manage", "Roles.Manage"]));

        var response = await _client.PutAsJsonAsync($"/api/users/{id}/roles", new { RoleIds = new[] { 5 } });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await response.Content.ReadAsStringAsync()).Should().Contain("ESCALATION");
        _factory.Auth.Users[id].Roles.Should().BeEmpty();
    }

    [Fact]
    public async Task AgentLogins_AreNotReachableThroughAdmin()
    {
        var id = _factory.Auth.AddUser("agent7", userType: "Agent");

        (await _client.GetAsync($"/api/users/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await _client.DeleteAsync($"/api/users/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        _factory.Auth.Users[id].IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task AuthServiceDown_Returns503()
    {
        _factory.Auth.IsDown = true;

        var response = await _client.GetAsync("/api/users");

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
    }

    [Fact]
    public async Task Migrations_DropTheAuditLogForeignKeyToApplicationUsers()
    {
        await FreshLatestDatabaseAsync();
        var foreignKeys = await _factory.InDbAsync(db => db.Database.SqlQueryRaw<string>(
            "SELECT name AS [Value] FROM sys.foreign_keys WHERE parent_object_id = OBJECT_ID('AuditLogs')").ToListAsync());

        foreignKeys.Should().BeEmpty();
    }

    // ── Retired user and role tables (finding #20, phase 4b step 4 and the release after) ──

    [Fact]
    public async Task Migrations_LeaveNoUserOrRoleTables()
    {
        await FreshLatestDatabaseAsync();
        (await TablesInSchemaAsync("dbo")).Should().BeEquivalentTo(["AuditLogs", "SystemConfigurations", "__EFMigrationsHistory"]);
        (await ScalarInDbAsync("SELECT COUNT(*) AS [Value] FROM sys.schemas WHERE name = 'admin_backup'")).Should().Be(0);
    }

    [Fact]
    public async Task RetireUserAndRoleTables_KeepsTheRows_DropsForeignKeysFromKeptTables_AndRollsBack()
    {
        await _factory.InDbAsync(async db =>
        {
            var migrator = await FreshDatabaseAtAsync(db, AuditLogUsesAuthIds.Id);

            // A user with a role, and the foreign key the SQL scripts give SystemConfigurations.
            await db.Database.ExecuteSqlRawAsync("""
                SET IDENTITY_INSERT ApplicationUsers ON;
                INSERT INTO ApplicationUsers (Id, Username, Email, PasswordHash, FirstName, LastName, IsActive, MaxAccessLevel, CreatedAt)
                VALUES (41, 'oldclerk', 'oldclerk@cog.test', 'x', 'Old', 'Clerk', 1, '', SYSUTCDATETIME());
                SET IDENTITY_INSERT ApplicationUsers OFF;
                INSERT INTO UserRoles (UserId, RoleId, AssignedAt, AssignedByUserId) VALUES (41, 5, SYSUTCDATETIME(), 1);
                ALTER TABLE SystemConfigurations ADD UpdatedByUserId int NULL
                    CONSTRAINT FK_SystemConfigurations_User REFERENCES ApplicationUsers (Id);
                """);

            await migrator.MigrateAsync(RetireUserAndRoleTables.Id);

            (await ScalarAsync(db, "SELECT COUNT(*) AS [Value] FROM admin_backup.UserRoles WHERE UserId = 41 AND RoleId = 5")).Should().Be(1);
            (await ScalarAsync(db, "SELECT COUNT(*) AS [Value] FROM sys.foreign_keys WHERE name = 'FK_SystemConfigurations_User'")).Should().Be(0);
            (await ScalarAsync(db, "SELECT COUNT(*) AS [Value] FROM sys.foreign_keys WHERE name = 'FK_UserRoles_ApplicationUsers_UserId'"))
                .Should().Be(1, "keys between the retired tables move with them");

            await migrator.MigrateAsync(AuditLogUsesAuthIds.Id);

            (await ScalarAsync(db, "SELECT COUNT(*) AS [Value] FROM dbo.ApplicationUsers WHERE Username = 'oldclerk'")).Should().Be(1);
            (await ScalarAsync(db, "SELECT COUNT(*) AS [Value] FROM sys.schemas WHERE name = 'admin_backup'")).Should().Be(0);

            await migrator.MigrateAsync(RetireUserAndRoleTables.Id);
            return true;
        });
        (await TablesInSchemaAsync(RetireUserAndRoleTables.BackupSchema)).Should().BeEquivalentTo(RetireUserAndRoleTables.Tables);
    }

    [Theory]
    [InlineData("DROP TABLE admin_backup.UserRoles;")]
    [InlineData("""
        DROP TABLE admin_backup.UserRoles; DROP TABLE admin_backup.RolePermissions;
        DROP TABLE admin_backup.ApplicationUsers; DROP TABLE admin_backup.Roles; DROP TABLE admin_backup.Permissions;
        """)]
    public async Task RetireUserAndRoleTables_Rollback_RefusesOnceBackupsAreDropped(string dropBackups)
    {
        var act = () => _factory.InDbAsync(async db =>
        {
            var migrator = await FreshDatabaseAtAsync(db, RetireUserAndRoleTables.Id);
            await db.Database.ExecuteSqlRawAsync(dropBackups);
            await migrator.MigrateAsync(AuditLogUsesAuthIds.Id);
            return true;
        });

        (await act.Should().ThrowAsync<SqlException>()).Which.Number.Should().Be(50031);
        (await TablesInSchemaAsync("dbo")).Should().NotContain("ApplicationUsers", "the refused rollback changes nothing");
    }

    [Fact]
    public async Task RetireUserAndRoleTables_Completes_WhenTheSqlScriptMovedTheTablesFirst()
    {
        await _factory.InDbAsync(async db =>
        {
            var migrator = await FreshDatabaseAtAsync(db, AuditLogUsesAuthIds.Id);

            // What the earlier hand-written 002_RetireUserAndRoleTables.sql left behind.
            await db.Database.ExecuteSqlRawAsync("EXEC(N'CREATE SCHEMA [admin_backup]');");
            foreach (var table in RetireUserAndRoleTables.Tables)
                await db.Database.ExecuteSqlRawAsync($"ALTER SCHEMA [admin_backup] TRANSFER [dbo].[{table}];");

            await migrator.MigrateAsync(RetireUserAndRoleTables.Id);
            return true;
        });

        (await _factory.InDbAsync(db => db.Database.GetAppliedMigrationsAsync())).Should().Contain(RetireUserAndRoleTables.Id);
        (await TablesInSchemaAsync(RetireUserAndRoleTables.BackupSchema)).Should().BeEquivalentTo(RetireUserAndRoleTables.Tables);
    }

    private const string InsertBackupUser = """
        SET IDENTITY_INSERT admin_backup.ApplicationUsers ON;
        INSERT INTO admin_backup.ApplicationUsers (Id, Username, Email, PasswordHash, FirstName, LastName, IsActive, MaxAccessLevel, CreatedAt)
        VALUES (41, 'oldclerk', 'oldclerk@cog.test', 'x', 'Old', 'Clerk', 1, '', SYSUTCDATETIME());
        SET IDENTITY_INSERT admin_backup.ApplicationUsers OFF;
        INSERT INTO admin_backup.UserRoles (UserId, RoleId, AssignedAt, AssignedByUserId) VALUES (41, 5, SYSUTCDATETIME(), 1);
        """;

    [Fact]
    public async Task DropAdminBackupTables_RefusesWhileRecentlyMovedBackupsHoldUsers_AndDropsNothing()
    {
        var act = () => _factory.InDbAsync(async db =>
        {
            var migrator = await FreshDatabaseAtAsync(db, RetireUserAndRoleTables.Id);
            await db.Database.ExecuteSqlRawAsync(InsertBackupUser);

            await migrator.MigrateAsync();
            return true;
        });

        (await act.Should().ThrowAsync<SqlException>()).Which.Number.Should().Be(DropAdminBackupTables.KeptForOneReleaseError);
        (await TablesInSchemaAsync(RetireUserAndRoleTables.BackupSchema)).Should().BeEquivalentTo(RetireUserAndRoleTables.Tables);
        (await ScalarInDbAsync("SELECT COUNT(*) AS [Value] FROM admin_backup.ApplicationUsers WHERE Id = 41")).Should().Be(1);
        (await _factory.InDbAsync(db => db.Database.GetAppliedMigrationsAsync())).Should().NotContain(DropAdminBackupTables.Id);
    }

    [Fact]
    public async Task UpdateThatSkippedARelease_MovesTheUsers_ButKeepsThemUntilTheNextRelease()
    {
        // A database from before RetireUserAndRoleTables, with a user, updated straight to the latest.
        var act = () => _factory.InDbAsync(async db =>
        {
            var migrator = await FreshDatabaseAtAsync(db, AuditLogUsesAuthIds.Id);
            await db.Database.ExecuteSqlRawAsync("""
                SET IDENTITY_INSERT ApplicationUsers ON;
                INSERT INTO ApplicationUsers (Id, Username, Email, PasswordHash, FirstName, LastName, IsActive, MaxAccessLevel, CreatedAt)
                VALUES (41, 'oldclerk', 'oldclerk@cog.test', 'x', 'Old', 'Clerk', 1, '', SYSUTCDATETIME());
                SET IDENTITY_INSERT ApplicationUsers OFF;
                """);

            await migrator.MigrateAsync();
            return true;
        });

        (await act.Should().ThrowAsync<SqlException>()).Which.Number.Should().Be(50034);
        var applied = await _factory.InDbAsync(db => db.Database.GetAppliedMigrationsAsync());
        applied.Should().Contain(RetireUserAndRoleTables.Id).And.NotContain(DropAdminBackupTables.Id);
        (await ScalarInDbAsync("SELECT COUNT(*) AS [Value] FROM admin_backup.ApplicationUsers WHERE Username = 'oldclerk'")).Should().Be(1);
    }

    [Fact]
    public async Task DropAdminBackupTables_WithTheEarlyDropMarker_DropsTheBackups_TheirForeignKeys_AndTheSchema()
    {
        await _factory.InDbAsync(async db =>
        {
            var migrator = await FreshDatabaseAtAsync(db, RetireUserAndRoleTables.Id);
            await db.Database.ExecuteSqlRawAsync(InsertBackupUser + $"""

                CREATE TABLE admin_backup.{DropAdminBackupTables.EarlyDropMarker} (Id int);
                CREATE TABLE dbo.KeptTable (Id int PRIMARY KEY, UserId int NULL
                    CONSTRAINT FK_KeptTable_BackupUser REFERENCES admin_backup.ApplicationUsers (Id));
                """);

            await migrator.MigrateAsync();

            (await ScalarAsync(db, "SELECT COUNT(*) AS [Value] FROM sys.schemas WHERE name = 'admin_backup'"))
                .Should().Be(0, "the marker is dropped with the backups");
            (await ScalarAsync(db, "SELECT COUNT(*) AS [Value] FROM sys.foreign_keys WHERE name = 'FK_KeptTable_BackupUser'")).Should().Be(0);
            (await ScalarAsync(db, "SELECT COUNT(*) AS [Value] FROM sys.tables WHERE name = 'KeptTable'")).Should().Be(1, "only the backups are dropped");
            return true;
        });

        (await _factory.InDbAsync(db => db.Database.GetAppliedMigrationsAsync())).Should().Contain(DropAdminBackupTables.Id);
    }

    [Fact]
    public async Task DropAdminBackupTables_KeepsTheSchema_WhenItHoldsOtherObjects()
    {
        await _factory.InDbAsync(async db =>
        {
            var migrator = await FreshDatabaseAtAsync(db, RetireUserAndRoleTables.Id);
            await db.Database.ExecuteSqlRawAsync("CREATE TABLE admin_backup.SomethingElse (Id int);");

            await migrator.MigrateAsync();
            return true;
        });

        (await TablesInSchemaAsync(RetireUserAndRoleTables.BackupSchema)).Should().BeEquivalentTo(["SomethingElse"]);
    }

    [Fact]
    public async Task DropAdminBackupTables_Completes_WhenTheSqlScriptDroppedTheSchemaFirst()
    {
        await _factory.InDbAsync(async db =>
        {
            var migrator = await FreshDatabaseAtAsync(db, RetireUserAndRoleTables.Id);

            // What the earlier hand-written 003_DropAdminBackupTables.sql left behind.
            foreach (var table in RetireUserAndRoleTables.Tables)
                await db.Database.ExecuteSqlRawAsync($"DROP TABLE [admin_backup].[{table}];");
            await db.Database.ExecuteSqlRawAsync("DROP SCHEMA [admin_backup];");

            await migrator.MigrateAsync();
            return true;
        });

        (await _factory.InDbAsync(db => db.Database.GetAppliedMigrationsAsync())).Should().Contain(DropAdminBackupTables.Id);
    }

    [Fact]
    public async Task Rollback_PastTheDrop_IsRefused_AndRestoresNothing()
    {
        // DropAdminBackupTables has no undo; RetireUserAndRoleTables then finds no backups.
        await FreshLatestDatabaseAsync();
        var act = () => _factory.InDbAsync(async db =>
        {
            await db.GetService<IMigrator>().MigrateAsync(AuditLogUsesAuthIds.Id);
            return true;
        });

        (await act.Should().ThrowAsync<SqlException>()).Which.Number.Should().Be(50031);
        (await TablesInSchemaAsync("dbo")).Should().NotContain("ApplicationUsers");
    }

    /// <summary>
    /// A new database with every migration applied. Tests that check the migrated schema start
    /// with it: the migration tests share the database and leave it at other migrations.
    /// </summary>
    private Task FreshLatestDatabaseAsync() => _factory.InDbAsync(db => FreshDatabaseAtAsync(db, null));

    /// <summary>A new, empty database migrated up to <paramref name="migrationId"/> (null: the latest).</summary>
    private static async Task<IMigrator> FreshDatabaseAtAsync(AdminDbContext db, string? migrationId)
    {
        await db.Database.EnsureDeletedAsync();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(migrationId);
        return migrator;
    }

    private Task<int> ScalarInDbAsync(string sql) => _factory.InDbAsync(db => ScalarAsync(db, sql));

    private Task<List<string>> TablesInSchemaAsync(string schema) =>
        _factory.InDbAsync(db => db.Database.SqlQueryRaw<string>(
            "SELECT name AS [Value] FROM sys.tables WHERE schema_id = SCHEMA_ID({0})", schema).ToListAsync());

    private static Task<int> ScalarAsync(AdminDbContext db, string sql) =>
        db.Database.SqlQueryRaw<int>(sql).SingleAsync();

    // ── GET /api/config ────────────────────────────────────────────────────────────

    [Fact]
    public async Task GetConfig_Returns200()
    {
        var response = await _client.GetAsync("/api/config");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task PutConfig_StoresAnEncryptedValue_AsCiphertext_AndNeverReturnsIt()
    {
        var put = await _client.PutAsJsonAsync("/api/config",
            new { Key = "smtp.password", Value = "s3cret", Category = "Mail", Description = "SMTP", IsEncrypted = true });
        var get = await _client.GetStringAsync("/api/config/smtp.password");

        put.StatusCode.Should().Be(HttpStatusCode.OK);
        (await put.Content.ReadAsStringAsync()).Should().NotContain("s3cret");
        get.Should().Contain("[ENCRYPTED]").And.NotContain("s3cret");
        var stored = await _factory.InDbAsync(db => db.SystemConfigurations.Where(c => c.Key == "smtp.password").Select(c => c.Value).SingleAsync());
        stored.Should().StartWith("enc:v1:").And.NotContain("s3cret");
        _factory.Services.GetRequiredService<AdminService.Security.ConfigValueProtector>()
            .Unprotect("smtp.password", stored).Should().Be("s3cret");
    }

    // ── GET /api/audit-logs ────────────────────────────────────────────────────────

    [Fact]
    public async Task GetAuditLogs_Returns200()
    {
        var response = await _client.GetAsync("/api/config/audit");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // ── /health ────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task HealthLive_Returns200()
    {
        var response = await _client.GetAsync("/health/live");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private record RoleSummary(int Id, string Name, bool IsSystemRole);
    private record UserSummary(int Id, string Username, string[] Roles);
    private record UserPage(List<UserSummary> Items, int TotalCount);
}

[CollectionDefinition("Admin Integration")]
public class AdminIntegrationCollection : ICollectionFixture<AdminApiFactory> { }

public class AdminApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly MsSqlContainer _sql = new MsSqlBuilder()
        .WithImage("mcr.microsoft.com/mssql/server:2022-latest")
        .WithPassword("Integration_Test_P@ss1")
        .Build();

    public async Task InitializeAsync() => await _sql.StartAsync();

    public new async Task DisposeAsync() => await _sql.DisposeAsync();

    private string GetTestConnectionString() => ConnectionStringFor("AdminServiceTest");

    /// <summary>A connection string for another database on the same SQL container.</summary>
    public string ConnectionStringFor(string database) =>
        new SqlConnectionStringBuilder(_sql.GetConnectionString()) { InitialCatalog = database }.ConnectionString;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        // Base appsettings.json no longer carries a signing key (review finding #1).
        builder.UseSetting("Jwt:SecretKey", Cog.ServiceDefaults.Security.JwtSigningKeyGuard.DevelopmentSigningKey);
        builder.UseSetting("ConfigEncryption:Key", AdminService.Security.ConfigValueProtector.DevelopmentKey);
        builder.ConfigureServices(services =>
        {
            var desc = services.SingleOrDefault(d =>
                d.ServiceType == typeof(DbContextOptions<AdminDbContext>));
            if (desc != null) services.Remove(desc);

            services.AddDbContext<AdminDbContext>(o => o.UseSqlServer(GetTestConnectionString()));

            // auth-service is faked behind the real handler chain (service token, acting user).
            services.AddHttpClient(AuthServiceClient.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => Auth);
        });
    }

    /// <summary>
    /// Mints a JWT signed with the same shared dev key/issuer/audience the service validates
    /// against (see appsettings.json "Jwt" section), matching the claim shape auth-service's
    /// TokenService issues.
    /// </summary>
    public string GenerateTestJwt(string role = "Admin", string[]? permissions = null)
    {
        permissions ??= ["Users.Manage", "Roles.Manage", "System.Config"];
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes("6UZhMYYN1EqSmi7rtNvpRBS46WsNbVuYZwXzNft7h8c="));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, "1"),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new("login_name", "testadmin"),
            new("user_type", "Employee"),
            new("domain_id", "1"),
            new(ClaimTypes.Role, role),
        };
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
        var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync();
    }

    /// <summary>In-memory auth-service the facade calls.</summary>
    public FakeAuthService Auth { get; } = new();

    public async Task<T> InDbAsync<T>(Func<AdminDbContext, Task<T>> query)
    {
        using var scope = Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<AdminDbContext>());
    }
}
