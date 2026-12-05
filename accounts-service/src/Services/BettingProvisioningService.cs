using System.Net.Http.Json;
using Cog.ServiceDefaults.Diagnostics;

namespace AccountsService.Services;

public interface IBettingProvisioningService
{
    /// <summary>
    /// Creates the agent in betting-service, or updates its parent if it already exists there.
    /// The parent is identified by <b>login name</b>: betting-service has its own ids, so an
    /// accounts-service id would point at the wrong agent (review finding #20, phase 0).
    /// </summary>
    Task ProvisionAgentAsync(
        string loginName, string? name, string? parentLoginName, int agentType,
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
/// <c>ServiceTokenHandler</c> on the "betting-service" HttpClient). Failures never fail the
/// caller, but they are reported through <see cref="ProvisioningTelemetry"/> so drift is visible.
/// </summary>
public class BettingProvisioningService(
    IHttpClientFactory httpClientFactory,
    ILogger<BettingProvisioningService> logger) : IBettingProvisioningService
{
    private const string Target = "betting-service";

    public Task ProvisionAgentAsync(
        string loginName, string? name, string? parentLoginName, int agentType,
        CancellationToken ct = default)
        => ProvisionAsync("/api/internal/agents", new
        {
            loginName,
            name,
            parentLoginName,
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
            using var resp = await client.PostAsJsonAsync(endpoint, body, ct);

            if (resp.IsSuccessStatusCode)
            {
                logger.LogInformation("Provisioned {EntityType} {Identity} in betting-service.", entityType, identity);
                return;
            }

            var bodyText = await resp.Content.ReadAsStringAsync(ct);
            ProvisioningTelemetry.ReportFailure(logger, Target, entityType, identity,
                ((int)resp.StatusCode).ToString(), bodyText);
        }
        catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException && !ct.IsCancellationRequested)
        {
            ProvisioningTelemetry.ReportFailure(logger, Target, entityType, identity, "unreachable", exception: ex);
        }
    }
}
