using AuthService.Configuration;
using AuthService.Data;
using AuthService.Entities;
using AuthService.Extensions;
using AuthService.Models.Requests;
using AuthService.Services;
using Cog.ServiceDefaults.Security;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using System.Security.Claims;
using Xunit;

namespace AuthService.Tests.Unit;

/// <summary>The lockout counter fails open: a cache outage must not lock everyone out.</summary>
public class LoginAttemptTrackerFailureTests
{
    private readonly IDistributedCache _cache = Substitute.For<IDistributedCache>();
    private DistributedLoginAttemptTracker Tracker() => new(_cache,
        Options.Create(new LoginLockoutOptions { MaxFailedAttempts = 2 }), NullLogger<DistributedLoginAttemptTracker>.Instance);

    [Fact]
    public async Task An_unreadable_counter_lets_the_attempt_through()
    {
        _cache.GetAsync(default!, default).ThrowsAsyncForAnyArgs(new InvalidOperationException("redis down"));

        (await Tracker().IsLockedOutAsync("p1", default)).Should().BeFalse();
    }

    [Fact]
    public async Task Failures_to_record_or_reset_are_swallowed()
    {
        _cache.GetAsync(default!, default).ReturnsForAnyArgs((byte[]?)null);
        _cache.SetAsync(default!, default!, default!, default).ThrowsAsyncForAnyArgs(new InvalidOperationException("redis down"));
        _cache.RemoveAsync(default!, default).ThrowsAsyncForAnyArgs(new InvalidOperationException("redis down"));

        await Tracker().Invoking(t => t.RecordFailureAsync("p1", default)).Should().NotThrowAsync();
        await Tracker().Invoking(t => t.ResetAsync("p1", default)).Should().NotThrowAsync();
    }

    [Fact]
    public async Task A_cancelled_request_is_not_mistaken_for_an_outage()
    {
        _cache.GetAsync(default!, default).ThrowsAsyncForAnyArgs(new OperationCanceledException());
        _cache.RemoveAsync(default!, default).ThrowsAsyncForAnyArgs(new OperationCanceledException());

        await Tracker().Invoking(t => t.IsLockedOutAsync("p1", default)).Should().ThrowAsync<OperationCanceledException>();
        await Tracker().Invoking(t => t.RecordFailureAsync("p1", default)).Should().ThrowAsync<OperationCanceledException>();
        await Tracker().Invoking(t => t.ResetAsync("p1", default)).Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task Counters_are_per_login_ignoring_case_and_spaces()
    {
        var cache = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));
        var tracker = new DistributedLoginAttemptTracker(cache,
            Options.Create(new LoginLockoutOptions { MaxFailedAttempts = 2 }), NullLogger<DistributedLoginAttemptTracker>.Instance);

        await tracker.RecordFailureAsync("Alice", default);
        await tracker.RecordFailureAsync(" alice ", default);

        (await tracker.IsLockedOutAsync("ALICE", default)).Should().BeTrue();
        (await tracker.IsLockedOutAsync("bob", default)).Should().BeFalse();
    }

    [Fact]
    public async Task A_garbled_counter_counts_as_zero()
    {
        var cache = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));
        await cache.SetStringAsync("auth:login-failures:p1", "not-a-number");

        (await Tracker2(cache).IsLockedOutAsync("p1", default)).Should().BeFalse();

        static DistributedLoginAttemptTracker Tracker2(IDistributedCache c) => new(c,
            Options.Create(new LoginLockoutOptions { MaxFailedAttempts = 1 }), NullLogger<DistributedLoginAttemptTracker>.Instance);
    }
}

public class ChangePasswordRequestValidatorTests
{
    private static readonly ChangePasswordRequestValidator Validator = new();

    [Fact]
    public void A_strong_new_password_that_differs_is_valid() =>
        Validator.Validate(new ChangePasswordRequest { CurrentPassword = "Old#Pass1", NewPassword = "New#Pass2" })
            .IsValid.Should().BeTrue();

    [Theory]
    [InlineData("", "New#Pass2", "CurrentPassword")]
    [InlineData("Old#Pass1", "short1A", "NewPassword")]
    [InlineData("Old#Pass1", "nouppercase1", "NewPassword")]
    [InlineData("Old#Pass1", "NoDigitsHere", "NewPassword")]
    [InlineData("Same#Pass1", "Same#Pass1", "NewPassword")]
    public void Rejects(string current, string next, string property) =>
        Validator.Validate(new ChangePasswordRequest { CurrentPassword = current, NewPassword = next })
            .Errors.Should().Contain(e => e.PropertyName == property);
}

/// <summary>Two refreshes racing with one token: the loser is treated as token reuse.</summary>
public class ConcurrentRefreshTests
{
    private sealed class ConflictOnce : SaveChangesInterceptor
    {
        public bool Armed { get; set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
        {
            if (!Armed) return ValueTask.FromResult(result);
            Armed = false;
            throw new DbUpdateConcurrencyException("The refresh token was rotated by another request.");
        }
    }

    [Fact]
    public async Task The_losing_refresh_fails_and_revokes_every_session_of_the_user()
    {
        var conflict = new ConflictOnce();
        await using var db = new AuthDbContext(new DbContextOptionsBuilder<AuthDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).AddInterceptors(conflict).Options);
        var jwt = new JwtOptions { SecretKey = "SuperSecretKeyForTestingPurposesOnly123!", Issuer = "i", Audience = "a" };
        var tokens = new TokenService(Options.Create(jwt));
        var user = new ApplicationUser { LoginName = "racer", PasswordHash = "x", IsActive = true };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        db.RefreshTokens.AddRange(
            new RefreshToken { UserId = user.Id, TokenHash = tokens.HashToken("raced"), ExpiresAt = DateTime.UtcNow.AddDays(1) },
            new RefreshToken { UserId = user.Id, TokenHash = tokens.HashToken("other-device"), ExpiresAt = DateTime.UtcNow.AddDays(1) });
        await db.SaveChangesAsync();
        var sut = new AuthService.Services.AuthService(db, tokens, Substitute.For<ILoginAttemptTracker>(),
            Options.Create(jwt), NullLogger<AuthService.Services.AuthService>.Instance);

        conflict.Armed = true;
        var result = await sut.RefreshAsync("raced", "10.0.0.1", default);

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("TOKEN_EXPIRED");
        db.ChangeTracker.Clear();
        (await db.RefreshTokens.ToListAsync()).Should().HaveCount(2).And.OnlyContain(t => t.IsRevoked)
            .And.OnlyContain(t => t.RevokedReason == "Concurrent refresh token reuse");
    }
}

public class UserServiceEdgeCaseTests : IDisposable
{
    private readonly AuthDbContext _db = new(new DbContextOptionsBuilder<AuthDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly UserService _sut;
    private static readonly CogPrincipal Admin = new ClaimsPrincipal(new ClaimsIdentity(
        [new Claim(CogClaimTypes.LoginName, "boss"), new Claim(CogClaimTypes.UserType, "Employee"), new Claim(ClaimTypes.Role, RoleNames.Admin)],
        "Bearer")).ToCogPrincipal();

    public UserServiceEdgeCaseTests()
    {
        _sut = new UserService(_db, NullLogger<UserService>.Instance);
        _db.Roles.Add(new Role { Id = 1, Name = RoleNames.Agent });
        _db.Users.Add(new ApplicationUser { Id = 9, LoginName = "p9", PasswordHash = BCrypt.Net.BCrypt.HashPassword("Old#Pass1", 4), IsActive = true });
        _db.SaveChanges();
    }

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task Unknown_role_ids_and_names_are_all_named_in_the_error()
    {
        var result = await _sut.CreateUserAsync(new CreateUserRequest
        {
            LoginName = "new1", Password = "New#Pass2", UserType = UserType.Agent, RoleIds = [1, 98, 99], RoleNames = ["Ghost"],
        }, Admin, default);

        result.ErrorCode.Should().Be("ROLE_NOT_FOUND");
        result.Error.Should().Be("Unknown role(s): 98, 99, Ghost");
        (await _db.Users.AnyAsync(u => u.LoginName == "new1")).Should().BeFalse();
    }

    [Fact]
    public async Task Assigning_to_an_unknown_user_or_an_unknown_role_is_refused()
    {
        (await _sut.AssignRoleAsync(404, 1, "boss", default)).ErrorCode.Should().Be("NOT_FOUND");
        (await _sut.AssignRoleAsync(9, 404, "boss", default)).ErrorCode.Should().Be("ROLE_NOT_FOUND");
        (await _db.UserRoles.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Removing_a_role_the_user_does_not_hold_is_a_no_op()
    {
        (await _sut.RemoveRoleAsync(9, 1, default)).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task Deactivating_or_changing_the_password_of_an_unknown_user_is_not_found()
    {
        (await _sut.DeactivateUserAsync(404, default)).ErrorCode.Should().Be("NOT_FOUND");
        (await _sut.ChangePasswordAsync(404, new ChangePasswordRequest { CurrentPassword = "a", NewPassword = "b" }, default))
            .ErrorCode.Should().Be("NOT_FOUND");
    }
}

public class RoleServiceEdgeCaseTests : IDisposable
{
    private sealed class FailSave(Exception error) : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default) => throw error;
    }

    private readonly AuthDbContext _db;
    private readonly RoleService _sut;

    public RoleServiceEdgeCaseTests()
    {
        _db = new AuthDbContext(new DbContextOptionsBuilder<AuthDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _db.Permissions.Add(new Permission { Id = 1, Name = PermissionNames.ReportsView, Category = "Reports" });
        _db.Roles.Add(new Role { Id = 5, Name = "Auditor", RolePermissions = { new RolePermission { PermissionId = 1 } } });
        _db.SaveChanges();
        _sut = new RoleService(_db, NullLogger<RoleService>.Instance);
    }

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task Updating_with_an_unknown_permission_is_refused_and_keeps_the_old_ones()
    {
        var result = await _sut.UpdateRoleAsync(5, new UpdateRoleRequest { IsActive = true, PermissionIds = [1, 77] }, "boss", default);

        result.ErrorCode.Should().Be("PERMISSION_NOT_FOUND");
        result.Error.Should().Contain("77");
        _db.ChangeTracker.Clear();
        (await _db.RolePermissions.Where(rp => rp.RoleId == 5).Select(rp => rp.PermissionId).ToListAsync()).Should().Equal(1);
    }

    [Fact]
    public async Task Updating_without_a_permission_list_keeps_the_current_permissions()
    {
        var result = await _sut.UpdateRoleAsync(5, new UpdateRoleRequest { IsActive = false }, "boss", default);

        result.IsSuccess.Should().BeTrue();
        result.Value!.IsActive.Should().BeFalse();
        result.Value.Permissions.Select(p => p.Id).Should().Equal(1);
    }

    [Fact]
    public async Task A_database_error_that_is_not_a_duplicate_name_is_not_hidden()
    {
        await using var db = new AuthDbContext(new DbContextOptionsBuilder<AuthDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .AddInterceptors(new FailSave(new DbUpdateException("disk full", new InvalidOperationException()))).Options);
        var sut = new RoleService(db, NullLogger<RoleService>.Instance);

        await sut.Invoking(s => s.CreateRoleAsync(new CreateRoleRequest { Name = "Auditor2" }, "boss", default))
            .Should().ThrowAsync<DbUpdateException>().WithMessage("disk full");
    }
}

public class LoginProtectionRegistrationTests
{
    [Fact]
    public void Without_configuration_the_defaults_apply_and_rejections_are_429()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddDistributedMemoryCache();
        services.AddLoginProtection(new ConfigurationBuilder().Build());
        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<IOptions<RateLimiterOptions>>().Value.RejectionStatusCode.Should().Be(StatusCodes.Status429TooManyRequests);
        provider.GetRequiredService<IOptions<LoginLockoutOptions>>().Value.Should().BeEquivalentTo(new LoginLockoutOptions());
        using var scope = provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<ILoginAttemptTracker>().Should().BeOfType<DistributedLoginAttemptTracker>();
        new AuthRateLimiting().Should().BeEquivalentTo(new { PermitLimit = 20, WindowSeconds = 60 });
    }
}
