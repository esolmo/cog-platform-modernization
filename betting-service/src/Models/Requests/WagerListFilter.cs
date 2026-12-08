namespace BettingService.Models.Requests;

/// <summary>Which of a customer's wagers to list.</summary>
public enum WagerListStatus
{
    /// <summary>Not graded yet (pending).</summary>
    Open,
    /// <summary>Graded: won, lost, pushed or no action.</summary>
    Settled
}

/// <summary>
/// Filters a customer's wager list. Settled wagers are dated by when they were graded, as the
/// legacy daily figures are; open wagers, and the whole list, by when they were placed.
/// <see cref="From"/> is inclusive and <see cref="To"/> exclusive.
/// </summary>
public sealed record WagerListFilter(WagerListStatus? Status = null, DateTimeOffset? From = null, DateTimeOffset? To = null)
{
    /// <summary>Every wager, newest first.</summary>
    public static readonly WagerListFilter All = new();

    /// <summary>Why the filter cannot be applied, or null when it can.</summary>
    public string? Problem => From is { } from && To is { } to && to <= from ? "'to' must be after 'from'." : null;
}
