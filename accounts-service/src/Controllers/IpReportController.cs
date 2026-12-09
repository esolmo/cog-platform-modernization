using AccountsService.Services;
using Cog.ServiceDefaults.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AccountsService.Controllers;

/// <summary>The agents' IP Checker (legacy <c>AgIpReport.asp</c>).</summary>
[ApiController]
[Route("api/agents/{agentId:int}/ip-report")]
[Authorize]
public class IpReportController(IIpReportService reports, IAccountAccessService access) : ControllerBase
{
    /// <summary>
    /// Addresses the agent's players (and its sub-agents') signed in from in the last
    /// <paramref name="days"/> (1–28): the ones two or more players shared; or, with
    /// <paramref name="customerId"/>, every address that player used; or, with
    /// <paramref name="ip"/>, the players on that address.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetIpReport(
        int agentId,
        [FromQuery] int days = 7,
        [FromQuery] int? customerId = null,
        [FromQuery] string? ip = null,
        CancellationToken ct = default)
    {
        if (!await access.CanAccessAgentAsync(User.ToCogPrincipal(), agentId, ct))
            return Forbid();

        var result = await reports.GetIpReportAsync(agentId, new IpReportQuery(days, customerId, ip), ct);
        if (result.IsSuccess) return Ok(result.Value);
        return result.ErrorCode switch
        {
            "NOT_FOUND"        => NotFound(new { result.Error, result.ErrorCode }),
            "AUTH_UNAVAILABLE" => StatusCode(StatusCodes.Status503ServiceUnavailable, new { result.Error, result.ErrorCode }),
            _                  => BadRequest(new { result.Error, result.ErrorCode }),
        };
    }
}
