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

    /// <summary>
    /// The position on every game with open bets (legacy Agent Position by game): per period,
    /// market and side, the straights' risk and to-win, what the agent wins or loses if that side
    /// wins, and the parlay, teaser and if-bet legs on it. <paramref name="agentId"/> works as for
    /// the weekly figures; <paramref name="sportTypeId"/> narrows it to one sport.
    /// </summary>
    [HttpGet("position")]
    [ProducesResponseType(typeof(PositionResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetPosition(
        [FromQuery] int? agentId = null,
        [FromQuery] int? sportTypeId = null,
        CancellationToken cancellationToken = default)
    {
        var result = await reports.GetPositionAsync(agentId, sportTypeId, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : this.ErrorResult(result.Error, result.ErrorCode);
    }
}
