namespace BettingService.Models.Responses;

public class GradeGameResponse
{
    public int     GameId        { get; set; }
    public int     WagersGraded  { get; set; }
    public int     WagersWon     { get; set; }
    public int     WagersLost    { get; set; }
    public int     WagersPushed  { get; set; }

    /// <summary>Graded no action (the stake is released): e.g. a leg without recorded points.</summary>
    public int     WagersNoAction { get; set; }
    public decimal TotalPayout   { get; set; }

    /// <summary>Graded wagers whose money movement in accounts-service failed; retry via POST /api/wagers/{id}/settle.</summary>
    public int     LedgerSettlementFailures { get; set; }
}
