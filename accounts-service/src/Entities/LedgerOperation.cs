namespace AccountsService.Entities;

/// <summary>
/// One money movement requested by another service (betting, lottery, casino) against a
/// customer's balance. accounts-service is the single ledger: other services never change
/// balances themselves, they post operations here.
/// <para>
/// <see cref="Reference"/> is the caller's idempotency key (unique), e.g.
/// <c>betting:wager:42</c> or <c>casino:deposit:9f1c...</c>. Re-posting the same reference
/// returns the original operation instead of moving money twice.
/// </para>
/// </summary>
public class LedgerOperation
{
    public long     Id                { get; set; }
    public string   Reference         { get; set; } = string.Empty;
    public int      CustomerId        { get; set; }
    public LedgerOperationKind   Kind   { get; set; }
    public LedgerOperationStatus Status { get; set; }

    /// <summary>Amount held, debited or credited. Always positive.</summary>
    public decimal  Amount            { get; set; }

    /// <summary>For settled holds: the customer's net result (+win, −loss, 0 push).</summary>
    public decimal? SettledNetAmount  { get; set; }

    /// <summary>Calling service, e.g. "betting".</summary>
    public string   Source            { get; set; } = string.Empty;
    public string?  Description       { get; set; }

    /// <summary>The CustomerTransaction this operation produced, if any.</summary>
    public int?     TransactionId     { get; set; }

    public DateTime CreatedAt         { get; set; } = DateTime.UtcNow;
    public string   CreatedBy         { get; set; } = string.Empty;
    public DateTime? ResolvedAt       { get; set; }

    public Customer Customer          { get; set; } = null!;
}

public enum LedgerOperationKind
{
    /// <summary>Reserve funds now, settle or release later (wagers).</summary>
    Hold   = 1,
    /// <summary>Immediate withdrawal from the customer's figure (lottery ticket, casino chip buy).</summary>
    Debit  = 2,
    /// <summary>Immediate deposit to the customer's figure (casino chip sale, refunds).</summary>
    Credit = 3
}

public enum LedgerOperationStatus
{
    Held     = 1,
    Settled  = 2,
    Released = 3,
    Posted   = 4
}

/// <summary>Bounds applied to every money movement.</summary>
public static class TransactionLimits
{
    public const decimal MaxAmount = 1_000_000m;
}
