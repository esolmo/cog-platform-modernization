using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Options;

namespace AuthService.Services;

public sealed class LoginLockoutOptions
{
    public const string SectionName = "Security:Lockout";

    /// <summary>Failed attempts allowed inside <see cref="WindowMinutes"/> before the login is locked.</summary>
    public int MaxFailedAttempts { get; set; } = 5;

    /// <summary>How long failures are remembered, and how long a locked login stays locked.</summary>
    public int WindowMinutes { get; set; } = 15;
}

/// <summary>
/// Per-login brute-force protection: after <see cref="LoginLockoutOptions.MaxFailedAttempts"/>
/// failures the login is refused for the rest of the window, even with the right password.
/// Complements the per-IP rate limiter on /api/auth/login, which cannot stop a distributed
/// credential-stuffing attack against one account.
/// </summary>
public interface ILoginAttemptTracker
{
    Task<bool> IsLockedOutAsync(string loginName, CancellationToken ct);
    Task RecordFailureAsync(string loginName, CancellationToken ct);
    Task ResetAsync(string loginName, CancellationToken ct);
}

/// <summary>
/// Stores failure counters in the distributed cache (Redis) so the limit holds across replicas.
/// Fails open on cache errors: a Redis outage must not lock every user out of the platform.
/// </summary>
public sealed class DistributedLoginAttemptTracker(
    IDistributedCache cache,
    IOptions<LoginLockoutOptions> options,
    ILogger<DistributedLoginAttemptTracker> logger) : ILoginAttemptTracker
{
    private readonly LoginLockoutOptions _options = options.Value;

    private static string Key(string loginName) => $"auth:login-failures:{loginName.Trim().ToLowerInvariant()}";

    public async Task<bool> IsLockedOutAsync(string loginName, CancellationToken ct)
    {
        try
        {
            return await ReadCountAsync(loginName, ct) >= _options.MaxFailedAttempts;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Login lockout check unavailable; allowing the attempt");
            return false;
        }
    }

    public async Task RecordFailureAsync(string loginName, CancellationToken ct)
    {
        try
        {
            var count = await ReadCountAsync(loginName, ct) + 1;
            await cache.SetStringAsync(Key(loginName), count.ToString(), new DistributedCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(_options.WindowMinutes)
            }, ct);

            if (count == _options.MaxFailedAttempts)
                logger.LogWarning("Login {LoginName} locked for {Minutes} minutes after {Count} failed attempts",
                    loginName, _options.WindowMinutes, count);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not record failed login attempt");
        }
    }

    public async Task ResetAsync(string loginName, CancellationToken ct)
    {
        try
        {
            await cache.RemoveAsync(Key(loginName), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not reset failed login counter");
        }
    }

    private async Task<int> ReadCountAsync(string loginName, CancellationToken ct)
    {
        var value = await cache.GetStringAsync(Key(loginName), ct);
        return int.TryParse(value, out var count) ? count : 0;
    }
}
