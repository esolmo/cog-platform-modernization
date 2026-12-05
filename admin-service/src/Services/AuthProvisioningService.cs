using System.Net.Http.Json;

namespace AdminService.Services;

public interface IAuthProvisioningService
{
    /// <summary>
    /// Creates a corresponding auth-service user so the new admin user can log in.
    /// Failures are non-fatal — the admin-service user is still created.
    /// </summary>
    Task ProvisionUserAsync(
        string username,
        string password,
        string? email,
        string? maxAccessLevel,
        IReadOnlyList<string> roleNames,
        CancellationToken ct = default);
}

/// <summary>
/// Calls auth-service with admin-service's own short-lived service token, attached by
/// <c>ServiceTokenHandler</c> on the named HttpClient. No admin password is stored or sent
/// (review finding #6).
/// </summary>
public class AuthProvisioningService(
    IHttpClientFactory httpClientFactory,
    ILogger<AuthProvisioningService> logger) : IAuthProvisioningService
{
    public const string HttpClientName = "auth-service";

    public async Task ProvisionUserAsync(
        string username,
        string password,
        string? email,
        string? maxAccessLevel,
        IReadOnlyList<string> roleNames,
        CancellationToken ct = default)
    {
        try
        {
            var client = httpClientFactory.CreateClient(HttpClientName);
            using var createResp = await client.PostAsJsonAsync("/api/users", new
            {
                loginName = username,
                password,
                email,
                userType  = "Employee",
                maxLevel  = maxAccessLevel,
                roleNames,
                createdBy = "admin-service"
            }, ct);

            if (createResp.IsSuccessStatusCode)
            {
                logger.LogInformation("Provisioned auth-service user for {Username}.", username);
            }
            else
            {
                var body = await createResp.Content.ReadAsStringAsync(ct);
                logger.LogWarning("Auth-service user creation failed ({Status}) for {Username}: {Body}",
                    (int)createResp.StatusCode, username, body);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not reach auth-service to provision {Username}. User created locally only.", username);
        }
    }
}
