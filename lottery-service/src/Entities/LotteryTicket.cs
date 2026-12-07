namespace LotteryService.Entities;

/// <summary>Where a ticket stands after its drawing.</summary>
public enum TicketStatus
{
    /// <summary>Bought; the drawing's result is not posted yet, or its payout has not reached the ledger.</summary>
    Pending = 0,
    /// <summary>At least one pick matched the result; the payout was credited.</summary>
    Won = 1,
    /// <summary>No pick matched the result.</summary>
    Lost = 2
}

public class LotteryTicket
{
    public long Id { get; set; }
    public long DrawingDetailId { get; set; }
    public int CustomerId { get; set; }
    public int AgentId { get; set; }
    public DateTime DateToPlay { get; set; }
    public DateTime EventDate { get; set; }
    public decimal Total { get; set; }
    public string Description { get; set; } = string.Empty;
    public DateTime PurchasedAt { get; set; } = DateTime.UtcNow;

    public TicketStatus Status { get; set; } = TicketStatus.Pending;

    /// <summary>The amount credited for the ticket's winning picks (0 when lost; null while pending).</summary>
    public decimal? Payout { get; set; }

    /// <summary>When the ticket was graded (UTC).</summary>
    public DateTime? GradedAt { get; set; }

    /// <summary>
    /// The drawing result version <see cref="Status"/> and <see cref="Payout"/> reflect (0 while
    /// pending). Lower than the drawing's version after a correction, until the ticket is re-graded.
    /// </summary>
    public int GradedVersion { get; set; }

    public DrawingDetail DrawingDetail { get; set; } = null!;
    public ICollection<LotteryPickEntry> Picks { get; set; } = new List<LotteryPickEntry>();
}
