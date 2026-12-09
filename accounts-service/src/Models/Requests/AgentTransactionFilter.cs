using AccountsService.Entities;

namespace AccountsService.Models.Requests;

/// <summary>
/// The kinds of non-wager transaction an agent's Customer Transactions report lists (legacy
/// <c>AgTransactions.asp</c> check boxes). Wager settlements are never listed.
/// </summary>
public enum TransactionCategory
{
    /// <summary>Money in: a credit by wire, cash, check or bank transfer.</summary>
    Deposit = 1,
    /// <summary>Money out: a debit by wire, cash, check or bank transfer.</summary>
    Withdrawal = 2,
    /// <summary>Free play awarded or taken back.</summary>
    FreePlay = 3,
    /// <summary>Credit, casino and manual adjustments and reversals.</summary>
    Adjustment = 4,
}

/// <summary>
/// Narrows an agent's Customer Transactions report. <see cref="From"/> is inclusive and
/// <see cref="To"/> exclusive, by transaction date, at most <see cref="MaxDays"/> apart;
/// <see cref="CustomerId"/> keeps one player; empty <see cref="Categories"/> means all of them.
/// </summary>
public sealed record AgentTransactionFilter(
    DateTimeOffset From,
    DateTimeOffset To,
    int? CustomerId = null,
    IReadOnlyCollection<TransactionCategory>? Categories = null)
{
    /// <summary>The longest period one report covers (the legacy "Last 90 Days").</summary>
    public const int MaxDays = 93;

    /// <summary>The payment types that move money in or out.</summary>
    public static readonly TransactionType[] MoneyTypes =
        [TransactionType.Wire, TransactionType.Cash, TransactionType.Check, TransactionType.BankTransfer];

    /// <summary>The adjustment types.</summary>
    public static readonly TransactionType[] AdjustmentTypes =
        [TransactionType.CreditAdjustment, TransactionType.CasinoAdjustment, TransactionType.ManualCorrection, TransactionType.Reversal];

    /// <summary>Why the filter cannot be applied, or null when it can.</summary>
    public string? Problem =>
        To <= From ? "'to' must be after 'from'."
        : To - From > TimeSpan.FromDays(MaxDays) ? $"The period may be at most {MaxDays} days."
        : null;

    /// <summary>The category of a transaction, or null for a wager settlement.</summary>
    public static TransactionCategory? CategoryOf(TransactionCode code, TransactionType type) => type switch
    {
        TransactionType.FreePlay => TransactionCategory.FreePlay,
        TransactionType.WagerSettlement => null,
        _ when AdjustmentTypes.Contains(type) => TransactionCategory.Adjustment,
        _ => code == TransactionCode.Credit ? TransactionCategory.Deposit : TransactionCategory.Withdrawal,
    };

    /// <summary>
    /// Parses a comma-separated list such as <c>Deposit,Withdrawal</c> (any case); null or blank
    /// means every category. Returns false on an unknown name.
    /// </summary>
    public static bool TryParseCategories(string? text, out IReadOnlyCollection<TransactionCategory> categories)
    {
        var parsed = new HashSet<TransactionCategory>();
        categories = parsed;
        if (string.IsNullOrWhiteSpace(text)) return true;
        foreach (var name in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!Enum.TryParse<TransactionCategory>(name, ignoreCase: true, out var category) || !Enum.IsDefined(category))
                return false;
            parsed.Add(category);
        }
        return true;
    }
}
