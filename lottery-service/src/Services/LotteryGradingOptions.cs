namespace LotteryService.Services;

/// <summary>Grading limits (configuration section <c>LotteryGrading</c>).</summary>
public sealed class LotteryGradingOptions
{
    public const string SectionName = "LotteryGrading";

    /// <summary>
    /// Tickets a request (post, correct, grade) grades before it answers; the rest are left to
    /// <see cref="LotteryGradingWorker"/>, so a large drawing cannot outlive the caller.
    /// </summary>
    public int MaxTicketsPerRequest { get; set; } = 2000;

    /// <summary>Seconds between the worker's rounds; 0 turns the worker off.</summary>
    public int WorkerIntervalSeconds { get; set; } = 60;

    /// <summary>Drawings the worker grades per round.</summary>
    public int WorkerDrawingsPerRound { get; set; } = 50;
}
