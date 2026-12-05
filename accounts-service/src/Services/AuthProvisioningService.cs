using System.Net.Http.Json;

namespace AccountsService.Services;

public interface IAuthProvisioningService
{
    /// <summary>
    /// Creates a corresponding auth-service login so a newly created agent can sign in.
    /// Failures are non-fatal — the accounts-service agent is still created; an operator
    /// can provision the login by hand later via auth-service's own user management.
    /// </summary>
    Task ProvisionAgentAsync(
        string loginName,
        string password,
        int domainEntityId,
        string roleName,
        CancellationToken ct = default);
}

/// <summary>
/// Calls auth-service with this service's own short-lived service token (attached by
/// <c>ServiceTokenHandler</c> on the "auth-service" HttpClient); no admin password is stored.
/// </summary>
public class AuthProvisioningService(
    IHttpClientFactory httpClientFactory,
    ILogger<AuthProvisioningService> logger) : IAuthProvisioningService
{
    public async Task ProvisionAgentAsync(
        string loginName,
        string password,
        int domainEntityId,
        string roleName,
        CancellationToken ct = default)
    {
        try
        {
            var client = httpClientFactory.CreateClient(ServiceClientNames.AuthService);
            var createResp = await client.PostAsJsonAsync("/api/users", new
            {
                loginName,
                password,
                userType       = "Agent",
                domainEntityId,
                roleNames      = new[] { roleName }
            }, ct);

            if (createResp.IsSuccessStatusCode)
            {
                logger.LogInformation("Provisioned auth-service login for agent {LoginName}.", loginName);
            }
            else
            {
                var body = await createResp.Content.ReadAsStringAsync(ct);
                logger.LogWarning("Auth-service login creation failed ({Status}) for agent {LoginName}: {Body}",
                    createResp.StatusCode, loginName, body);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Could not reach auth-service to provision agent {LoginName}. Agent created locally only.", loginName);
        }
    }
}
