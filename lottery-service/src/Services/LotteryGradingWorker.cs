using Microsoft.Extensions.Options;

namespace LotteryService.Services;

/// <summary>
/// Finishes grading in the background: every <see cref="LotteryGradingOptions.WorkerIntervalSeconds"/>
/// it grades drawings with a posted result that still have tickets to grade or re-grade (left by
/// a request's ticket limit, a refused payout or adjustment, or a crash). Grading is idempotent
/// (ledger references), so a round that overlaps a request, or another replica's worker, moves
/// no money twice.
/// </summary>
public sealed class LotteryGradingWorker(
    IServiceScopeFactory scopes,
    IOptions<LotteryGradingOptions> options,
    TimeProvider clock,
    ILogger<LotteryGradingWorker> logger) : BackgroundService
{
    // Rounds walk the drawings by id and wrap around, so drawings that stay outstanding (e.g. a
    // payout the ledger keeps refusing) cannot hold back the ones after them.
    private long _afterDrawingId;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = options.Value.WorkerIntervalSeconds;
        if (interval <= 0)
        {
            logger.LogInformation("Lottery grading worker is off ({Section}:WorkerIntervalSeconds = {Interval})",
                LotteryGradingOptions.SectionName, interval);
            return;
        }

        // The first round waits one interval, so startup (migrations) is over before it runs.
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(interval), clock);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
                await RunRoundAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }
    }

    /// <summary>One round; failures are logged and the next round tries again.</summary>
    public async Task RunRoundAsync(CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var grading = scope.ServiceProvider.GetRequiredService<ILotteryGradingService>();
            var perRound = Math.Max(1, options.Value.WorkerDrawingsPerRound);
            var graded = await grading.GradeOutstandingDrawingsAsync(perRound, _afterDrawingId, ct);
            _afterDrawingId = graded.Count == perRound ? graded[^1] : 0;
            if (graded.Count > 0)
                logger.LogInformation("Lottery grading worker graded {Drawings} drawing(s): {DrawingIds}", graded.Count, graded);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutting down.
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Lottery grading worker round failed; retrying next round");
        }
    }
}
