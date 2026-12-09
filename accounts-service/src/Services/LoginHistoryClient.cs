using System.Net.Http.Json;
using AccountsService.Common;

namespace AccountsService.Services;

/// <summary>A customer's sign-ins from one address, as auth-service records them (UTC).</summary>
public sealed record CustomerLoginIp(int CustomerId, string IpAddress, int Logins, DateTime FirstAt, DateTime LastAt);

public interface ILoginHistoryClient
{
    /// <summary>
    /// Where the given customers signed in from since <paramref name="since"/>. AUTH_UNAVAILABLE
    /// when auth-service cannot be reached or refuses.
    /// </summary>
    Task<Result<IReadOnlyList<CustomerLoginIp>>> GetCustomerLoginIpsAsync(
        IReadOnlyCollection<int> customerIds, DateTimeOffset since, CancellationToken ct);
}

/// <summary>Asks auth-service's login history, with this service's own token, in batches.</summary>
public sealed class LoginHistoryClient(IHttpClientFactory httpClientFactory, ILogger<LoginHistoryClient> logger) : ILoginHistoryClient
{
    /// <summary>Customers per request; auth-service takes at most 10,000.</summary>
    public const int BatchSize = 5_000;

    public async Task<Result<IReadOnlyList<CustomerLoginIp>>> GetCustomerLoginIpsAsync(
        IReadOnlyCollection<int> customerIds, DateTimeOffset since, CancellationToken ct)
    {
        var rows = new List<CustomerLoginIp>();
        var client = httpClientFactory.CreateClient(ServiceClientNames.AuthService);
        try
        {
            foreach (var batch in customerIds.Chunk(BatchSize))
            {
                using var response = await client.PostAsJsonAsync("/api/login-history/customer-ips",
                    new { customerIds = batch, since }, ct);
                if (!response.IsSuccessStatusCode)
                {
                    logger.LogError("auth-service refused the login history: {Status}", (int)response.StatusCode);
                    return Unavailable();
                }
                rows.AddRange(await response.Content.ReadFromJsonAsync<List<CustomerLoginIp>>(ct) ?? []);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException
                                   || ex is TaskCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogError(ex, "auth-service login history is unavailable");
            return Unavailable();
        }
        return Result<IReadOnlyList<CustomerLoginIp>>.Success(rows);
    }

    private static Result<IReadOnlyList<CustomerLoginIp>> Unavailable() =>
        Result<IReadOnlyList<CustomerLoginIp>>.Failure("Sign-in history is unavailable; try again shortly.", "AUTH_UNAVAILABLE");
}
