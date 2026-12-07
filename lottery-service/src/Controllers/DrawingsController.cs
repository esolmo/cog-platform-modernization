using Cog.ServiceDefaults.Security;
using LotteryService.Authorization;
using LotteryService.Common;
using LotteryService.Models;
using LotteryService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LotteryService.Controllers;

/// <summary>
/// Drawing results and ticket grading. Only Admin, lottery managers (LotteryManager, staff with Lottery.Manage) and service tokens: a result
/// pays customers.
/// </summary>
[ApiController]
[Route("api/lottery/drawings")]
[Authorize]
public class DrawingsController(ILotteryGradingService grading) : ControllerBase
{
    /// <summary>
    /// Drawings held in the last <paramref name="days"/> days (1-31, default 7), newest first, with
    /// their results and pending tickets: the results screen's list.
    /// </summary>
    [HttpGet("results")]
    [ProducesResponseType<List<DrawingResultDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetRecentResults([FromQuery] int days = 7, CancellationToken ct = default)
    {
        if (!CanGrade(User.ToCogPrincipal())) return Forbidden();
        return Ok(await grading.GetRecentDrawingsAsync(days, ct));
    }

    /// <summary>
    /// Posts the drawing's result (the drawn digits in order) and grades its tickets. Posting the
    /// same result again re-runs grading; a different result is refused (409).
    /// </summary>
    [HttpPut("{id:long}/result")]
    [ProducesResponseType<GradingSummaryDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> PostResult(long id, [FromBody] PostResultRequest request, CancellationToken ct)
    {
        var caller = User.ToCogPrincipal();
        if (!CanGrade(caller)) return Forbidden();

        return ToResponse(await grading.PostResultAsync(id, request.WinningNumbers, caller.AuditName, ct));
    }

    /// <summary>
    /// Corrects a posted result (Admin only: winnings already paid are taken back). Records the
    /// previous and new digits, the reason and who corrected it, then re-grades every ticket and
    /// credits or debits the difference in its payout.
    /// </summary>
    [HttpPut("{id:long}/result/correction")]
    [ProducesResponseType<GradingSummaryDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> CorrectResult(long id, [FromBody] CorrectResultRequest request, CancellationToken ct)
    {
        var caller = User.ToCogPrincipal();
        if (!caller.HasUnrestrictedAccess)
            return Problem(title: "Only an Admin can correct a posted result.", statusCode: StatusCodes.Status403Forbidden);

        return ToResponse(await grading.CorrectResultAsync(id, request.WinningNumbers, request.Reason, caller.AuditName, ct));
    }

    /// <summary>Grades the drawing's pending tickets again, e.g. winners whose payout accounts-service refused.</summary>
    [HttpPost("{id:long}/grade")]
    [ProducesResponseType<GradingSummaryDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Grade(long id, CancellationToken ct)
    {
        if (!CanGrade(User.ToCogPrincipal())) return Forbidden();

        return ToResponse(await grading.GradeDrawingAsync(id, ct));
    }

    private static bool CanGrade(CogPrincipal caller) => caller.CanManageLottery();

    private ObjectResult Forbidden() =>
        Problem(title: "Only Admin and lottery managers can see and post results or grade tickets.", statusCode: StatusCodes.Status403Forbidden);

    private IActionResult ToResponse(Result<GradingSummaryDto> result)
    {
        if (result.IsSuccess) return Ok(result.Value);

        var body = new { error = result.Error, code = result.ErrorCode };
        return result.ErrorCode switch
        {
            "NOT_FOUND"             => NotFound(body),
            "RESULT_ALREADY_POSTED" or "CONFLICT" => Conflict(body),
            "DRAWING_NOT_HELD" or "RESULT_NOT_POSTED" => UnprocessableEntity(body),
            _                       => BadRequest(body)
        };
    }
}
