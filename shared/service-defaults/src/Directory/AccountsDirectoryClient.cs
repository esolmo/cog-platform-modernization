using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Cog.ServiceDefaults.Security;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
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

    /// <summary>How long an agent subtree is reused. Agent moves take this long to apply.</summary>
    public TimeSpan SubtreeCacheDuration { get; set; } = TimeSpan.FromSeconds(60);
}

public sealed class AccountsDirectoryClient(
    HttpClient http,
    IMemoryCache cache,
    AccountsDirectoryOptions options,
    ILogger<AccountsDirectoryClient> logger) : IAccountsDirectoryClient
{
    public const string HttpClientName = "accounts-directory";

    public Task<DirectoryLookup<DirectoryCustomer>> GetCustomerAsync(int customerId, CancellationToken ct) =>
        GetCachedAsync<DirectoryCustomer>($"directory:customer:{customerId}",
            $"api/directory/customers/{customerId}", options.CustomerCacheDuration, ct);

    public Task<DirectoryLookup<DirectoryCustomer>> GetCustomerByLoginAsync(string loginName, CancellationToken ct) =>
        GetCachedAsync<DirectoryCustomer>($"directory:customer-login:{loginName.ToLowerInvariant()}",
            $"api/directory/customers/by-login/{Uri.EscapeDataString(loginName)}", options.CustomerCacheDuration, ct);

    public Task<DirectoryLookup<DirectoryAgentSubtree>> GetAgentSubtreeAsync(int agentId, CancellationToken ct) =>
        GetCachedAsync<DirectoryAgentSubtree>($"directory:subtree:{agentId}",
            $"api/directory/agents/{agentId}/subtree", options.SubtreeCacheDuration, ct);

    private async Task<DirectoryLookup<T>> GetCachedAsync<T>(string cacheKey, string path, TimeSpan ttl, CancellationToken ct)
        where T : class
    {
        if (cache.TryGetValue(cacheKey, out T? cached) && cached is not null)
            return DirectoryLookup<T>.Found(cached);

        var lookup = await FetchAsync<T>(path, ct);
        if (lookup.Outcome == DirectoryOutcome.Found && ttl > TimeSpan.Zero)
            cache.Set(cacheKey, lookup.Value, ttl);
        return lookup;
    }

    private async Task<DirectoryLookup<T>> FetchAsync<T>(string path, CancellationToken ct) where T : class
    {
        try
        {
            using var response = await http.GetAsync(path, ct);
            if (response.StatusCode == HttpStatusCode.NotFound)
                return DirectoryLookup<T>.NotFound;

            if (!response.IsSuccessStatusCode)
            {
                logger.LogError("Directory lookup {Path} failed with HTTP {Status}", path, (int)response.StatusCode);
                return DirectoryLookup<T>.Unavailable;
            }

            var value = await response.Content.ReadFromJsonAsync<T>(ct);
            if (value is null)
            {
                logger.LogError("Directory lookup {Path} returned an empty body", path);
                return DirectoryLookup<T>.Unavailable;
            }
            return DirectoryLookup<T>.Found(value);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
                                   || ex is TaskCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Directory lookup {Path}: accounts-service unreachable", path);
            return DirectoryLookup<T>.Unavailable;
        }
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
