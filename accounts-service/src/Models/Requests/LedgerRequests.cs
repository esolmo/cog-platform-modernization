using AccountsService.Entities;

namespace AccountsService.Models.Requests;

/// <summary>
/// Identifies the customer either by accounts-service id or by login name (betting-service
/// has its own id space and only shares the login name). Exactly one must be supplied.
/// </summary>
public abstract class LedgerCustomerRequest
{
    /// <summary>Caller's idempotency key, unique across the ledger (max 100 chars).</summary>
    public string  Reference         { get; set; } = string.Empty;
    public int?    CustomerId        { get; set; }
    public string? CustomerLoginName { get; set; }
    public decimal Amount            { get; set; }
    public string? Description       { get; set; }
}

/// <summary>Reserve <see cref="LedgerCustomerRequest.Amount"/> (a wager's risk).</summary>
public sealed class CreateHoldRequest : LedgerCustomerRequest;

/// <summary>Immediate debit or credit of the customer's figure.</summary>
public sealed class PostLedgerEntryRequest : LedgerCustomerRequest
{
    public TransactionType Type { get; set; } = TransactionType.CasinoAdjustment;
}

/// <summary>
/// Settles a hold. <see cref="NetAmount"/> is the customer's result: the win amount for a
/// winning wager, minus the risk for a loss, 0 for a push.
/// </summary>
public sealed class SettleHoldRequest
{
    public decimal NetAmount   { get; set; }
    public string? Description { get; set; }
}
