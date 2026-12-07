namespace LotteryService.Entities;

/// <summary>
/// One correction of a posted drawing result: what it was, what it became, why and who changed it.
/// Rows are only added, never changed.
/// </summary>
public class DrawingResultCorrection
{
    public long Id { get; set; }
    public long DrawingDetailId { get; set; }

    /// <summary>The result version this correction created (the first posted result is version 1).</summary>
    public int ResultVersion { get; set; }

    public string PreviousNumbers { get; set; } = string.Empty;
    public string NewNumbers { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public string CorrectedBy { get; set; } = string.Empty;
    public DateTime CorrectedAt { get; set; }

    public DrawingDetail DrawingDetail { get; set; } = null!;
}
