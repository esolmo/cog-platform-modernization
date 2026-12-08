using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ReportsService.Services;

/// <summary>
/// Readiness: the legacy COGDB answers a trivial query. Every report reads it, so a pod that
/// cannot reach it should stop receiving traffic (liveness does not run this check).
/// </summary>
public sealed class LegacyDatabaseHealthCheck(IConfiguration configuration) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        try
        {
            await using var conn = new SqlConnection(configuration.GetConnectionString("DefaultConnection"));
            await conn.OpenAsync(ct);
            await using var cmd = new SqlCommand("SELECT 1", conn) { CommandTimeout = 5 };
            await cmd.ExecuteScalarAsync(ct);
            return HealthCheckResult.Healthy();
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // The exception goes to the health-check log, not to the response body.
            return new HealthCheckResult(context.Registration.FailureStatus, "The reports database cannot be reached.", ex);
        }
    }
}
