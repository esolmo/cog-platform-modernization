namespace AccountsService.Models.Responses;

public sealed class LedgerOperationResponse
{
    public long     Id                { get; init; }
    public string   Reference         { get; init; } = string.Empty;
    public int      CustomerId        { get; init; }
    public string   Kind              { get; init; } = string.Empty;
    public string   Status            { get; init; } = string.Empty;
    public decimal  Amount            { get; init; }
    public decimal? SettledNetAmount  { get; init; }
    public int?     TransactionId     { get; init; }
    public DateTime CreatedAt         { get; init; }
    public DateTime? ResolvedAt       { get; init; }

    /// <summary>Customer's figure and spending power after this operation (null on replays).</summary>
    public decimal? CurrentBalance    { get; init; }
    public decimal? AvailableCredit   { get; init; }

    /// <summary>True when the reference had already been processed and nothing moved now.</summary>
    public bool     IsReplay          { get; init; }
}
