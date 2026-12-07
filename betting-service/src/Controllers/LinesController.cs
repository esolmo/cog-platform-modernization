using BettingService.Authorization;
using BettingService.Models.Requests;
using BettingService.Models.Responses;
using BettingService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BettingService.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class LinesController(ILineService lineService) : ControllerBase
{
    /// <param name="gamePeriodId">The period.</param>
    /// <param name="agentId">
    /// Optional: the lines as this accounts-service agent's customers are offered them, with the
    /// shade of the agent or, without one, of the nearest agent above it. Lines managers and Admin
    /// may ask for any agent, an agent for itself and the agents below it (otherwise 403).
    /// </param>
    /// <param name="cancellationToken">Cancellation.</param>
    [HttpGet("{gamePeriodId:int}")]
    [ProducesResponseType(typeof(LineSetResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> GetLines(int gamePeriodId, [FromQuery] int? agentId, CancellationToken cancellationToken)
    {
        var result = await lineService.GetLinesByGamePeriodAsync(gamePeriodId, agentId, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : this.ErrorResult(result.Error, result.ErrorCode);
    }

    [HttpPut("{gamePeriodId:int}/spread")]
    [Authorize(Policy = BettingPolicies.SetLines)]
    [ProducesResponseType(typeof(LineSetResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SetSpread(
        int gamePeriodId,
        [FromBody] SetSpreadRequest request,
        CancellationToken cancellationToken)
    {
        var result = await lineService.SetSpreadAsync(gamePeriodId, request, cancellationToken);
        if (!result.IsSuccess)
            return this.ErrorResult(result.Error, result.ErrorCode);
        return Ok(result.Value);
    }

    [HttpPut("{gamePeriodId:int}/moneyline")]
    [Authorize(Policy = BettingPolicies.SetLines)]
    [ProducesResponseType(typeof(LineSetResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SetMoneyLine(
        int gamePeriodId,
        [FromBody] SetMoneyLineRequest request,
        CancellationToken cancellationToken)
    {
        var result = await lineService.SetMoneyLineAsync(gamePeriodId, request, cancellationToken);
        if (!result.IsSuccess)
            return this.ErrorResult(result.Error, result.ErrorCode);
        return Ok(result.Value);
    }

    [HttpPut("{gamePeriodId:int}/total")]
    [Authorize(Policy = BettingPolicies.SetLines)]
    [ProducesResponseType(typeof(LineSetResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SetTotal(
        int gamePeriodId,
        [FromBody] SetTotalRequest request,
        CancellationToken cancellationToken)
    {
        var result = await lineService.SetTotalAsync(gamePeriodId, request, cancellationToken);
        if (!result.IsSuccess)
            return this.ErrorResult(result.Error, result.ErrorCode);
        return Ok(result.Value);
    }

    /// <summary>
    /// Sets an agent's shade on the period: lines managers, Admin and staff with Lines.Shade for any
    /// agent, master agents and agents for themselves and the agents below them (legacy agent
    /// "manage lines"); 403 otherwise.
    /// </summary>
    [HttpPost("{gamePeriodId:int}/shade")]
    [Authorize(Policy = BettingPolicies.ShadeLines)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ApplyShade(
        int gamePeriodId,
        [FromBody] ApplyShadeRequest request,
        CancellationToken cancellationToken)
    {
        var result = await lineService.ApplyShadeAsync(gamePeriodId, request, cancellationToken);
        return result.IsSuccess ? NoContent() : this.ErrorResult(result.Error, result.ErrorCode);
    }

    /// <summary>The agent's own shade on the period (404 when it has none of its own).</summary>
    [HttpGet("{gamePeriodId:int}/shade/{agentId:int}")]
    [Authorize(Policy = BettingPolicies.ShadeLines)]
    [ProducesResponseType(typeof(LineShadeResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetShade(int gamePeriodId, int agentId, CancellationToken cancellationToken)
    {
        var result = await lineService.GetShadeAsync(gamePeriodId, agentId, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : this.ErrorResult(result.Error, result.ErrorCode);
    }

    [HttpDelete("{gamePeriodId:int}/shade/{agentId:int}")]
    [Authorize(Policy = BettingPolicies.ShadeLines)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RemoveShade(
        int gamePeriodId,
        int agentId,
        CancellationToken cancellationToken)
    {
        var result = await lineService.RemoveShadeAsync(gamePeriodId, agentId, cancellationToken);
        return result.IsSuccess ? NoContent() : this.ErrorResult(result.Error, result.ErrorCode);
    }
}
