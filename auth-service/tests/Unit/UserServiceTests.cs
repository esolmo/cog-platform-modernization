using Xunit;
using AuthService.Data;
using AuthService.Entities;
using AuthService.Models.Requests;
using AuthService.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Cog.ServiceDefaults.Security;
using Microsoft.Extensions.Logging.Abstractions;
using System.Security.Claims;

namespace AuthService.Tests.Unit;

public class UserServiceTests : IDisposable
{
    private readonly AuthDbContext _db;
    private readonly UserService   _sut;

    public UserServiceTests()
    {
        var options = new DbContextOptionsBuilder<AuthDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _db  = new AuthDbContext(options);
        _sut = new UserService(_db, NullLogger<UserService>.Instance);

        SeedRoles();
    }

    private static CogPrincipal Caller(string userType, params string[] roles) =>
        new ClaimsPrincipal(new ClaimsIdentity(
            new[] { new Claim("login_name", "caller"), new Claim("user_type", userType) }
                .Concat(roles.Select(r => new Claim(ClaimTypes.Role, r))),
            authenticationType: "Bearer")).ToCogPrincipal();

    private static readonly CogPrincipal TestAdmin  = Caller("Employee", RoleNames.Admin);
    private static readonly CogPrincipal MasterAgent = Caller("Agent", RoleNames.MasterAgent);

    // ── Privilege escalation guard (code review finding #1) ──────────────────

    [Fact]
    public async Task MasterAgent_CannotGrantAdminRole()
    {
        var result = await _sut.CreateUserAsync(new CreateUserRequest
        {
            LoginName = "escalate", Password = "TestPass123!", UserType = UserType.Agent,
            RoleNames = [RoleNames.Admin]
        }, MasterAgent, CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("FORBIDDEN");
        (await _db.Users.AnyAsync(u => u.LoginName == "escalate")).Should().BeFalse();
    }

    [Fact]
    public async Task MasterAgent_CannotGrantAdminRoleById()
    {
        var result = await _sut.CreateUserAsync(new CreateUserRequest
        {
            LoginName = "escalate2", Password = "TestPass123!", UserType = UserType.Agent, RoleIds = [2] // Admin
        }, MasterAgent, CancellationToken.None);

        result.ErrorCode.Should().Be("FORBIDDEN");
    }

    [Fact]
    public async Task MasterAgent_CannotLinkLoginToDomainEntity()
    {
        var result = await _sut.CreateUserAsync(new CreateUserRequest
        {
            LoginName = "impersonator", Password = "TestPass123!", UserType = UserType.Customer,
            DomainEntityId = 1, RoleNames = [RoleNames.CustomerWeb]
        }, MasterAgent, CancellationToken.None);

        result.ErrorCode.Should().Be("FORBIDDEN");
    }

    [Fact]
    public async Task MasterAgent_CannotCreateEmployee()
    {
        var result = await _sut.CreateUserAsync(new CreateUserRequest
        {
            LoginName = "staff", Password = "TestPass123!", UserType = UserType.Employee
        }, MasterAgent, CancellationToken.None);

        result.ErrorCode.Should().Be("FORBIDDEN");
    }

    [Fact]
    public async Task MasterAgent_CanCreateSubAgentLogin()
    {
        var result = await _sut.CreateUserAsync(new CreateUserRequest
        {
            LoginName = "sub1", Password = "TestPass123!", UserType = UserType.Agent,
            RoleNames = [RoleNames.SubAgent]
        }, MasterAgent, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Roles.Should().BeEquivalentTo([RoleNames.SubAgent]);
    }

    [Fact]
    public async Task PlainAgent_CannotCreateUsers()
    {
        var result = await _sut.CreateUserAsync(new CreateUserRequest
        {
            LoginName = "x1", Password = "TestPass123!", UserType = UserType.Customer
        }, Caller("Agent", RoleNames.Agent), CancellationToken.None);

        result.ErrorCode.Should().Be("FORBIDDEN");
    }

    [Fact]
    public async Task ServiceToken_CanProvisionLinkedLogin()
    {
        var service = Caller("Service", CogRoles.Service);
        var result = await _sut.CreateUserAsync(new CreateUserRequest
        {
            LoginName = "provisioned", Password = "TestPass123!", UserType = UserType.Agent,
            DomainEntityId = 9, RoleNames = [RoleNames.MasterAgent]
        }, service, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.DomainEntityId.Should().Be(9);
    }

    [Fact]
    public async Task UnknownRole_IsRejected()
    {
        var result = await _sut.CreateUserAsync(new CreateUserRequest
        {
            LoginName = "x2", Password = "TestPass123!", RoleNames = ["NoSuchRole"]
        }, TestAdmin, CancellationToken.None);

        result.ErrorCode.Should().Be("ROLE_NOT_FOUND");
    }

    [Fact]
    public async Task ChangePassword_RevokesExistingRefreshTokens()
    {
        var user = await _sut.CreateUserAsync(new CreateUserRequest
        {
            LoginName = "rotator", Password = "OldPass123!", RoleIds = []
        }, TestAdmin, CancellationToken.None);
        _db.RefreshTokens.Add(new RefreshToken
        {
            UserId = user.Value!.Id, TokenHash = "h1", ExpiresAt = DateTime.UtcNow.AddDays(1)
        });
        await _db.SaveChangesAsync();

        var result = await _sut.ChangePasswordAsync(user.Value.Id,
            new ChangePasswordRequest { CurrentPassword = "OldPass123!", NewPassword = "NewPass456!" },
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        (await _db.RefreshTokens.SingleAsync(t => t.TokenHash == "h1")).IsRevoked.Should().BeTrue();
    }

    [Fact]
    public async Task CreateUser_WithValidRequest_ReturnsNewUser()
    {
        var request = new CreateUserRequest
        {
            LoginName      = "newagent",
            Password       = "NewPass123!",
            UserType       = UserType.Agent,
            DomainEntityId = 5,
            RoleIds        = [1]
        };

        var result = await _sut.CreateUserAsync(request, TestAdmin, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.LoginName.Should().Be("newagent");
        result.Value.UserType.Should().Be("Agent");
        result.Value.IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task CreateUser_WithDuplicateLoginName_ReturnsFailure()
    {
        await _sut.CreateUserAsync(
            new CreateUserRequest { LoginName = "dupe", Password = "TestPass123!", RoleIds = [] },
            TestAdmin, CancellationToken.None);

        var result = await _sut.CreateUserAsync(
            new CreateUserRequest { LoginName = "dupe", Password = "AnotherPass123!", RoleIds = [] },
            TestAdmin, CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("DUPLICATE_LOGIN");
    }

    [Fact]
    public async Task GetUserById_WithExistingUser_ReturnsUser()
    {
        var created = await _sut.CreateUserAsync(
            new CreateUserRequest { LoginName = "findme", Password = "FindMe123!", RoleIds = [] },
            TestAdmin, CancellationToken.None);

        var result = await _sut.GetUserByIdAsync(created.Value!.Id, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.LoginName.Should().Be("findme");
    }

    [Fact]
    public async Task GetUserById_WithNonExistentId_ReturnsFailure()
    {
        var result = await _sut.GetUserByIdAsync(99999, CancellationToken.None);
        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("NOT_FOUND");
    }

    [Fact]
    public async Task AssignRole_WithValidIds_AddsRole()
    {
        var user = await _sut.CreateUserAsync(
            new CreateUserRequest { LoginName = "roletest", Password = "RoleTest123!", RoleIds = [] },
            TestAdmin, CancellationToken.None);

        var result = await _sut.AssignRoleAsync(user.Value!.Id, 1, "admin", CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        var updated = await _sut.GetUserByIdAsync(user.Value.Id, CancellationToken.None);
        updated.Value!.Roles.Should().Contain(RoleNames.Agent);
    }

    [Fact]
    public async Task AssignRole_Idempotent_DoesNotDuplicate()
    {
        var user = await _sut.CreateUserAsync(
            new CreateUserRequest { LoginName = "idempotent", Password = "Idempotent123!", RoleIds = [1] },
            TestAdmin, CancellationToken.None);

        await _sut.AssignRoleAsync(user.Value!.Id, 1, "admin", CancellationToken.None);

        var roles = await _db.UserRoles.Where(ur => ur.UserId == user.Value.Id).ToListAsync();
        roles.Should().HaveCount(1, "duplicate role assignment must be ignored");
    }

    [Fact]
    public async Task RemoveRole_WithAssignedRole_RemovesIt()
    {
        var user = await _sut.CreateUserAsync(
            new CreateUserRequest { LoginName = "removetest", Password = "Remove123!", RoleIds = [1] },
            TestAdmin, CancellationToken.None);

        await _sut.RemoveRoleAsync(user.Value!.Id, 1, CancellationToken.None);

        var updated = await _sut.GetUserByIdAsync(user.Value.Id, CancellationToken.None);
        updated.Value!.Roles.Should().NotContain(RoleNames.Agent);
    }

    [Fact]
    public async Task DeactivateUser_SetsIsActiveToFalse()
    {
        var user = await _sut.CreateUserAsync(
            new CreateUserRequest { LoginName = "deactivate", Password = "Deact123!", RoleIds = [] },
            TestAdmin, CancellationToken.None);

        await _sut.DeactivateUserAsync(user.Value!.Id, CancellationToken.None);

        var deactivated = await _db.Users.FindAsync(user.Value.Id);
        deactivated!.IsActive.Should().BeFalse();
    }

    [Fact]
    public async Task ChangePassword_WithCorrectCurrentPassword_Succeeds()
    {
        var user = await _sut.CreateUserAsync(
            new CreateUserRequest { LoginName = "pwdchange", Password = "OldPass123!", RoleIds = [] },
            TestAdmin, CancellationToken.None);

        var result = await _sut.ChangePasswordAsync(
            user.Value!.Id,
            new ChangePasswordRequest { CurrentPassword = "OldPass123!", NewPassword = "NewPass456!" },
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();

        var dbUser  = await _db.Users.FindAsync(user.Value.Id);
        var matches = BCrypt.Net.BCrypt.Verify("NewPass456!", dbUser!.PasswordHash);
        matches.Should().BeTrue();
    }

    [Fact]
    public async Task ChangePassword_WithWrongCurrentPassword_ReturnsFailure()
    {
        var user = await _sut.CreateUserAsync(
            new CreateUserRequest { LoginName = "pwdwrong", Password = "OldPass123!", RoleIds = [] },
            TestAdmin, CancellationToken.None);

        var result = await _sut.ChangePasswordAsync(
            user.Value!.Id,
            new ChangePasswordRequest { CurrentPassword = "WrongPass!", NewPassword = "NewPass456!" },
            CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("INVALID_PASSWORD");
    }

    private void SeedRoles()
    {
        _db.Roles.Add(new Role { Id = 1, Name = RoleNames.Agent,  Description = "Agent",  CreatedBy = "seed", CreatedAt = DateTime.UtcNow });
        _db.Roles.Add(new Role { Id = 2, Name = RoleNames.Admin,  Description = "Admin",  CreatedBy = "seed", CreatedAt = DateTime.UtcNow });
        _db.Roles.Add(new Role { Id = 3, Name = RoleNames.SubAgent,    Description = "SubAgent",    CreatedBy = "seed", CreatedAt = DateTime.UtcNow });
        _db.Roles.Add(new Role { Id = 4, Name = RoleNames.MasterAgent, Description = "MasterAgent", CreatedBy = "seed", CreatedAt = DateTime.UtcNow });
        _db.Roles.Add(new Role { Id = 6, Name = RoleNames.CustomerWeb, Description = "CustomerWeb", CreatedBy = "seed", CreatedAt = DateTime.UtcNow });
        _db.SaveChanges();
    }

    public void Dispose() => _db.Dispose();
}
