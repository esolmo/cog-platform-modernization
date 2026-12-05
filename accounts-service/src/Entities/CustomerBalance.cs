namespace AccountsService.Entities;

/// <summary>
/// Migrated from legacy CustomerBalance table.
/// One-to-one with Customer; owned by customer bounded context.
/// </summary>
public class CustomerBalance
{
    public int     CustomerId              { get; set; }
    public decimal CreditLimit             { get; set; }
    public decimal WagerLimit              { get; set; }
    public decimal CurrentBalance          { get; set; }
    public decimal PendingWagerBalance     { get; set; }
    public int     PendingWagerCount       { get; set; }
    public decimal TempCreditAdjustment    { get; set; }
    public DateTime? TempCreditAdjExpiry   { get; set; }
    public decimal FreePlayBalance         { get; set; }
    public decimal FreePlayPendingBalance  { get; set; }
    public int     FreePlayPendingCount    { get; set; }

    /// <summary>
    /// Optimistic-concurrency token. Regenerated on every save of this row
    /// (AccountsDbContext.SaveChanges), so two concurrent balance updates can never both
    /// commit from the same starting balance (lost update).
    /// </summary>
    public Guid    Version                 { get; set; } = Guid.NewGuid();

    /// <summary>
    /// Spending power. <see cref="CurrentBalance"/> is the customer's figure (a Credit raises it,
    /// a Debit lowers it), so available = credit line + temporary adjustment + figure − money
    /// already at risk in pending wagers/holds. (Previously the figure was subtracted, so every
    /// deposit reduced the amount a customer could wager.)
    /// </summary>
    public decimal AvailableCredit =>
        CreditLimit + TempCreditAdjustment + CurrentBalance - PendingWagerBalance;

    public Customer Customer { get; set; } = null!;
}
