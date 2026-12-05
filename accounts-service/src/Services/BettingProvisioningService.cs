using System.Net.Http.Json;

namespace AccountsService.Services;

public interface IBettingProvisioningService
{
    Task ProvisionAgentAsync(
        string loginName, string? name, int? parentAgentId, int agentType,
        CancellationToken ct = default);

    Task ProvisionCustomerAsync(
        string loginName, string agentLoginName,
        string? email, string? phone,
        decimal maxStraightWager, decimal maxParlayWager,
        decimal maxTeaserWager, decimal maxIfBetWager,
        decimal creditLimit,
        CancellationToken ct = default);
}

/// <summary>
/// Mirrors agents/customers into betting-service using a service token (attached by
/// <c>ServiceTokenHandler</c> on the "betting-service" HttpClient).
/// </summary>
public class BettingProvisioningService(
    IHttpClientFactory httpClientFactory,
    ILogger<BettingProvisioningService> logger) : IBettingProvisioningService
{
    public Task ProvisionAgentAsync(
        string loginName, string? name, int? parentAgentId, int agentType,
        CancellationToken ct = default)
        => ProvisionAsync("/api/internal/agents", new
        {
            loginName,
            name,
            parentAgentId,
            agentType,
        }, loginName, "agent", ct);

    public Task ProvisionCustomerAsync(
        string loginName, string agentLoginName,
        string? email, string? phone,
        decimal maxStraightWager, decimal maxParlayWager,
        decimal maxTeaserWager, decimal maxIfBetWager,
        decimal creditLimit,
        CancellationToken ct = default)
        => ProvisionAsync("/api/internal/customers", new
        {
            loginName,
            agentLoginName,
            email,
            phone,
            maxStraightWager,
            maxParlayWager,
            maxTeaserWager,
            maxIfBetWager,
            creditLimit,
        }, loginName, "customer", ct);

    private async Task ProvisionAsync(string endpoint, object body, string identity, string entityType, CancellationToken ct)
    {
        try
        {
            var client = httpClientFactory.CreateClient(ServiceClientNames.BettingService);
            var resp = await client.PostAsJsonAsync(endpoint, body, ct);

            if (resp.IsSuccessStatusCode)
                logger.LogInformation("Provisioned {EntityType} {Identity} in betting-service.", entityType, identity);
            else
            {
                var bodyText = await resp.Content.ReadAsStringAsync(ct);
                logger.LogWarning("Betting-service provisioning failed ({Status}) for {EntityType} {Identity}: {Body}",
                    resp.StatusCode, entityType, identity, bodyText);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Could not reach betting-service to provision {EntityType} {Identity}. Created locally only.",
                entityType, identity);
        }
    }
}
