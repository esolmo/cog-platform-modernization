namespace LotteryService.Entities;

public class DrawingDetail
{
    public long Id { get; set; }
    public int LotteryGameId { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateTime DrawingDate { get; set; }
    public string TimeZoneId { get; set; } = "UTC";
    public int MinutesToDraw { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>
    /// The drawn digits in order ("123" for Pick 3, "1234" for Pick 4), or null until the result
    /// is posted. Tickets are paid from it; only an Admin correction changes it afterwards.
    /// </summary>
    public string? WinningNumbers { get; set; }

    /// <summary>0 before a result is posted, 1 for the posted result, +1 for each correction.</summary>
    public int ResultVersion { get; set; }

    /// <summary>When the result was posted (UTC).</summary>
    public DateTime? ResultPostedAt { get; set; }

    /// <summary>Who posted the result (login name, or "system").</summary>
    public string? ResultPostedBy { get; set; }

    public LotteryGame LotteryGame { get; set; } = null!;
    public ICollection<LotteryTicket> Tickets { get; set; } = new List<LotteryTicket>();
    public ICollection<DrawingResultCorrection> Corrections { get; set; } = new List<DrawingResultCorrection>();
}
