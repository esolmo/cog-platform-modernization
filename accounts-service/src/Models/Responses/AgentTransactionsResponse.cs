namespace AccountsService.Models.Responses;

/// <summary>A transaction on an agent's Customer Transactions report: who it is for, and its kind.</summary>
public sealed class AgentTransactionResponse : TransactionResponse
{
    public string CustomerLoginName { get; set; } = string.Empty;
    /// <summary>The player's agent now.</summary>
    public int    AgentId           { get; set; }
    public string AgentLoginName    { get; set; } = string.Empty;
    /// <summary>Deposit, Withdrawal, FreePlay or Adjustment.</summary>
    public string Category          { get; set; } = string.Empty;
}

/// <summary>
/// A page of an agent's Customer Transactions (legacy <c>AgTransactions.asp</c>), newest first,
/// with the credits and debits of every transaction the filter matches, not only this page.
/// </summary>
public sealed class AgentTransactionsResponse
{
    public IReadOnlyList<AgentTransactionResponse> Items { get; init; } = [];
    public int     TotalCount   { get; init; }
    public int     Page         { get; init; }
    public int     PageSize     { get; init; }
    public decimal TotalCredits { get; init; }
    public decimal TotalDebits  { get; init; }
}
