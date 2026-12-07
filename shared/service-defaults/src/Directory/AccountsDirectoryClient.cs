using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Cog.ServiceDefaults.Security;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Cog.ServiceDefaults.Directory;

/// <summary>
/// Read-only client for accounts-service's directory (<c>/api/directory</c>): customers, their
/// status and wager limits, and agent subtrees. Replaces services' own copies of that data
/// (review finding #20, phase 1). Successful lookups are cached briefly; "not found" and
/// failures are never cached, and a failure is never turned into a guessed value.
/// </summary>
public interface IAccountsDirectoryClient
{
    Task<DirectoryLookup<DirectoryCustomer>> GetCustomerAsync(int customerId, CancellationToken ct);
    Task<DirectoryLookup<DirectoryCustomer>> GetCustomerByLoginAsync(string loginName, CancellationToken ct);
    Task<DirectoryLookup<DirectoryAgentSubtree>> GetAgentSubtreeAsync(int agentId, CancellationToken ct);

    /// <summary>The agent and the agents above it, nearest first.</summary>
    Task<DirectoryLookup<DirectoryAgentAncestry>> GetAgentAncestryAsync(int agentId, CancellationToken ct);
}

public enum DirectoryOutcome
{
    Found,
    NotFound,
    /// <summary>accounts-service could not answer. Callers fail the request (503); never assume.</summary>
    Unavailable
}

public readonly record struct DirectoryLookup<T>(DirectoryOutcome Outcome, T? Value) where T : class
{
    public static DirectoryLookup<T> Found(T value) => new(DirectoryOutcome.Found, value);
    public static readonly DirectoryLookup<T> NotFound = new(DirectoryOutcome.NotFound, null);
    public static readonly DirectoryLookup<T> Unavailable = new(DirectoryOutcome.Unavailable, null);
}

public sealed class AccountsDirectoryOptions
{
    public const string SectionName = "Services:AccountsService:Directory";

    /// <summary>How long a customer lookup is reused. Status and limit changes take this long to apply.</summary>
    public TimeSpan CustomerCacheDuration { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>How long an agent subtree or ancestry is reused. Agent moves take this long to apply.</summary>
    public TimeSpan SubtreeCacheDuration { get; set; } = TimeSpan.FromSeconds(60);
}

/// <summary>
/// Process-wide state shared by every <see cref="AccountsDirectoryClient"/> (a transient typed
/// client): lookups in flight, so concurrent misses for one key make a single request, and the
/// last time an outage was logged at Error, so an outage does not log once per request.
/// Register as a singleton (done by <see cref="AccountsDirectoryClientExtensions.AddAccountsDirectoryClient"/>).
/// </summary>
public sealed class AccountsDirectoryRuntime(TimeProvider clock)
{
    public static readonly TimeSpan ErrorLogInterval = TimeSpan.FromSeconds(30);

    private readonly ConcurrentDictionary<string, Lazy<Task>> _inFlight = new();
    private long _lastErrorLogTicks;   // 0 = year 1, so the first failure always logs (MinValue would overflow)

    public AccountsDirectoryRuntime() : this(TimeProvider.System) { }

    /// <summary>
    /// Runs <paramref name="fetch"/> once per key at a time; concurrent callers share its result.
    /// The fetch runs without any one caller's token (so one caller giving up does not fail the
    /// others; the HTTP timeout bounds it); each caller still stops waiting on its own token.
    /// </summary>
    internal async Task<T> CoalesceAsync<T>(string key, Func<Task<T>> fetch, CancellationToken ct)
    {
        var entry = new Lazy<Task>(() => RunAndForgetAsync(key, fetch));
        var shared = _inFlight.GetOrAdd(key, entry);
        return await ((Task<T>)shared.Value).WaitAsync(ct);
    }

    private async Task<T> RunAndForgetAsync<T>(string key, Func<Task<T>> fetch)
    {
        try { return await fetch(); }
        finally { _inFlight.TryRemove(key, out _); }
    }

    /// <summary>True at most once per <see cref="ErrorLogInterval"/>: the first failure of an outage.</summary>
    internal bool ShouldLogFailureAsError()
    {
        var now = clock.GetUtcNow().UtcTicks;
        var last = Interlocked.Read(ref _lastErrorLogTicks);
        return now - last >= ErrorLogInterval.Ticks
            && Interlocked.CompareExchange(ref _lastErrorLogTicks, now, last) == last;
    }
}

public sealed class AccountsDirectoryClient(
    HttpClient http,
    IMemoryCache cache,
    AccountsDirectoryOptions options,
    AccountsDirectoryRuntime runtime,
    ILogger<AccountsDirectoryClient> logger) : IAccountsDirectoryClient
{
    public const string HttpClientName = "accounts-directory";
    public const string MeterName = "Cog.Directory";

    private static readonly Meter Meter = new(MeterName);
    private static readonly Counter<long> Failures = Meter.CreateCounter<long>(
        "cog.directory.failures", unit: "{failure}",
        description: "accounts-service directory lookups answered Unavailable.");

    public Task<DirectoryLookup<DirectoryCustomer>> GetCustomerAsync(int customerId, CancellationToken ct) =>
        GetCachedAsync<DirectoryCustomer>($"directory:customer:{customerId}",
            $"api/directory/customers/{customerId}", options.CustomerCacheDuration, ct);

    /// <remarks>
    /// "." and ".." are dot segments a URI resolves away (escaping leaves dots), so they would name
    /// another directory path: no customer has such a login, and nothing is requested.
    /// </remarks>
    public Task<DirectoryLookup<DirectoryCustomer>> GetCustomerByLoginAsync(string loginName, CancellationToken ct) =>
        loginName is "." or ".." || string.IsNullOrEmpty(loginName)
            ? Task.FromResult(DirectoryLookup<DirectoryCustomer>.NotFound)
            : GetCachedAsync<DirectoryCustomer>($"directory:customer-login:{loginName.ToLowerInvariant()}",
            $"api/directory/customers/by-login/{Uri.EscapeDataString(loginName)}", options.CustomerCacheDuration, ct);

    public Task<DirectoryLookup<DirectoryAgentSubtree>> GetAgentSubtreeAsync(int agentId, CancellationToken ct) =>
        GetCachedAsync<DirectoryAgentSubtree>($"directory:subtree:{agentId}",
            $"api/directory/agents/{agentId}/subtree", options.SubtreeCacheDuration, ct);

    public Task<DirectoryLookup<DirectoryAgentAncestry>> GetAgentAncestryAsync(int agentId, CancellationToken ct) =>
        GetCachedAsync<DirectoryAgentAncestry>($"directory:ancestry:{agentId}",
            $"api/directory/agents/{agentId}/ancestry", options.SubtreeCacheDuration, ct);

    private async Task<DirectoryLookup<T>> GetCachedAsync<T>(string cacheKey, string path, TimeSpan ttl, CancellationToken ct)
        where T : class
    {
        ct.ThrowIfCancellationRequested();
        if (cache.TryGetValue(cacheKey, out T? cached) && cached is not null)
            return DirectoryLookup<T>.Found(cached);

        return await runtime.CoalesceAsync(cacheKey, async () =>
        {
            var lookup = await FetchAsync<T>(path);
            if (lookup.Outcome == DirectoryOutcome.Found && ttl > TimeSpan.Zero)
                cache.Set(cacheKey, lookup.Value, ttl);
            return lookup;
        }, ct);
    }

    private async Task<DirectoryLookup<T>> FetchAsync<T>(string path) where T : class
    {
        try
        {
            using var response = await http.GetAsync(path);
            if (response.StatusCode == HttpStatusCode.NotFound)
                return await IsDirectoryNotFoundAsync(response)
                    ? DirectoryLookup<T>.NotFound
                    : Unavailable<T>(path, "404 not from the directory (base URL or proxy?)");

            if (!response.IsSuccessStatusCode)
                return Unavailable<T>(path, $"HTTP {(int)response.StatusCode}");

            var value = await response.Content.ReadFromJsonAsync<T>();
            return value is null ? Unavailable<T>(path, "empty body") : DirectoryLookup<T>.Found(value);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            // Not the caller's cancellation: callers stop waiting in CoalesceAsync, not here.
            return Unavailable<T>(path, "unreachable", ex);
        }
    }

    private static async Task<bool> IsDirectoryNotFoundAsync(HttpResponseMessage response)
    {
        try
        {
            using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
            return body.RootElement.ValueKind == JsonValueKind.Object
                && body.RootElement.TryGetProperty("type", out var type)
                && type.ValueKind == JsonValueKind.String
                && type.GetString() == DirectoryProblemTypes.NotFound;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private DirectoryLookup<T> Unavailable<T>(string path, string reason, Exception? exception = null) where T : class
    {
        Failures.Add(1, new KeyValuePair<string, object?>("reason", reason.Split(' ')[0]));
        if (runtime.ShouldLogFailureAsError())
            logger.LogError(exception,
                "Directory lookup {Path} failed: {Reason}. Further failures are logged at Debug for {Interval}",
                path, reason, AccountsDirectoryRuntime.ErrorLogInterval);
        else
            logger.LogDebug(exception, "Directory lookup {Path} failed: {Reason}", path, reason);
        return DirectoryLookup<T>.Unavailable;
    }
}

public static class AccountsDirectoryClientExtensions
{
    /// <summary>
    /// Registers <see cref="IAccountsDirectoryClient"/> against <c>Services:AccountsService:BaseUrl</c>
    /// (default http://localhost:5020), authenticated with this service's own service token.
    /// Cache durations come from <c>Services:AccountsService:Directory</c>.
    /// Requires <c>AddCogJwtAuthentication</c>, which registers the token handler.
    /// </summary>
    public static IServiceCollection AddAccountsDirectoryClient(this IServiceCollection services, IConfiguration configuration)
    {
        var baseUrl = configuration["Services:AccountsService:BaseUrl"] ?? "http://localhost:5020";
        var options = configuration.GetSection(AccountsDirectoryOptions.SectionName).Get<AccountsDirectoryOptions>()
                      ?? new AccountsDirectoryOptions();

        services.AddMemoryCache();
        services.AddSingleton(options);
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(sp => new AccountsDirectoryRuntime(sp.GetRequiredService<TimeProvider>()));
        services.AddHttpClient<AccountsDirectoryClient>(AccountsDirectoryClient.HttpClientName, client =>
            {
                client.BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/");
                client.Timeout = TimeSpan.FromSeconds(5);
            })
            .AddHttpMessageHandler<ServiceTokenHandler>();
        services.AddTransient<IAccountsDirectoryClient>(sp => sp.GetRequiredService<AccountsDirectoryClient>());
        return services;
    }
}
