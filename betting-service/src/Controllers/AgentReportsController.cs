using BettingService.Models.Responses;
using BettingService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BettingService.Controllers;

/// <summary>The legacy agent menu's reports that come from wagers (accounts-ui's Reports).</summary>
[ApiController]
[Route("api/agent-reports")]
[Authorize]
public class AgentReportsController(IAgentReportService reports) : ControllerBase
{
    /// <summary>
    /// What each player won or lost per day, by when the bets were graded (legacy Weekly
    /// Figures). Days are counted in <paramref name="timeZone"/> (IANA, e.g. America/New_York);
    /// <paramref name="from"/> is inclusive, <paramref name="to"/> exclusive, at most 31 days.
    /// <paramref name="agentId"/> narrows it to that agent and the agents under it; without it an
    /// agent sees its whole subtree.
    /// </summary>
    [HttpGet("weekly-figures")]
    [ProducesResponseType(typeof(WeeklyFiguresResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetWeeklyFigures(
        [FromQuery] DateTimeOffset from,
        [FromQuery] DateTimeOffset to,
        [FromQuery] int? agentId = null,
        [FromQuery] string timeZone = "UTC",
        CancellationToken cancellationToken = default)
    {
        var result = await reports.GetWeeklyFiguresAsync(agentId, from, to, timeZone, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : this.ErrorResult(result.Error, result.ErrorCode);
    }
}
