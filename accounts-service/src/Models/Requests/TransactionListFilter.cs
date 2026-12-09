using AccountsService.Entities;

namespace AccountsService.Models.Requests;

/// <summary>
/// Filters a customer's transaction list (legacy "All Activity" and "Non-Wager Actions").
/// <see cref="From"/> is inclusive and <see cref="To"/> exclusive, by transaction date;
/// <see cref="ExcludeWagers"/> leaves out the wager settlements, keeping deposits,
/// withdrawals and adjustments.
/// </summary>
public sealed record TransactionListFilter(
    DateTimeOffset? From = null,
    DateTimeOffset? To = null,
    bool ExcludeWagers = false)
{
    /// <summary>Every transaction, newest first.</summary>
    public static readonly TransactionListFilter All = new();

    /// <summary>The transaction type that records a graded wager.</summary>
    public const TransactionType WagerType = TransactionType.WagerSettlement;

    /// <summary>Why the filter cannot be applied, or null when it can.</summary>
    public string? Problem => From is { } from && To is { } to && to <= from ? "'to' must be after 'from'." : null;
}
