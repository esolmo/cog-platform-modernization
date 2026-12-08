using AlertsService.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AlertsService.Services;

public sealed class AlertPurgeOptions
{
    public const string SectionName = "AlertPurge";

    /// <summary>Minutes between purges; 0 or less turns the purge off.</summary>
    public int IntervalMinutes { get; set; } = 60;

    /// <summary>How long an expired alert is kept before it is deleted (for questions about it).</summary>
    public int RetentionHours { get; set; } = 24;

    /// <summary>Alerts deleted per statement, so a large backlog never holds one long lock.</summary>
    public int BatchSize { get; set; } = 1000;
}

/// <summary>
/// Deletes alerts that expired more than <see cref="AlertPurgeOptions.RetentionHours"/> ago, with
/// their attributes and legs (cascade), every <see cref="AlertPurgeOptions.IntervalMinutes"/>.
/// Expired alerts are never shown, so without this the table only grows. Deleting is idempotent:
/// several replicas purging at once only repeat work.
/// </summary>
public sealed class ExpiredAlertPurgeWorker(
    IServiceScopeFactory scopes,
    IOptions<AlertPurgeOptions> options,
    TimeProvider clock,
    ILogger<ExpiredAlertPurgeWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = options.Value.IntervalMinutes;
        if (interval <= 0)
        {
            logger.LogInformation("Expired-alert purge is off ({Section}:IntervalMinutes = {Interval})",
                AlertPurgeOptions.SectionName, interval);
            return;
        }

        // The first purge waits one interval, so start-up (migrations) is over before it runs.
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(interval), clock);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
                await PurgeAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }
    }

    /// <summary>One purge; returns how many alerts it deleted. Failures are logged and the next purge tries again.</summary>
    public async Task<int> PurgeAsync(CancellationToken ct)
    {
        var settings = options.Value;
        var cutoff = clock.GetUtcNow().UtcDateTime.AddHours(-Math.Max(0, settings.RetentionHours));
        var batchSize = Math.Max(1, settings.BatchSize);
        var total = 0;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AlertsDbContext>();
            int deleted;
            do
            {
                deleted = await db.AlertTickets
                    .Where(t => t.ExpiresAt < cutoff)
                    .OrderBy(t => t.Id)
                    .Take(batchSize)
                    .ExecuteDeleteAsync(ct);
                total += deleted;
            }
            while (deleted == batchSize);

            if (total > 0)
                logger.LogInformation("Purged {Count} alert(s) that expired before {Cutoff:O}", total, cutoff);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutting down; what was deleted stays deleted.
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Expired-alert purge failed after deleting {Count} alert(s); retrying next interval", total);
        }
        return total;
    }
}
