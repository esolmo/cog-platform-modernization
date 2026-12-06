using BettingService.Models.Requests;
using BettingService.Models.Responses;
using BettingService.Services;
using Cog.ServiceDefaults.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BettingService.Controllers;

/// <summary>
/// Teasers: anyone signed in can see which are offered (to place one); LinesManager and Admin set
/// them up and suspend them.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize]
public class TeasersController(ITeaserService teaserService) : ControllerBase
{
    /// <param name="includeSuspended">Also list suspended teasers (LinesManager, Admin; 403 otherwise).</param>
    /// <param name="cancellationToken">Cancellation.</param>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<TeaserResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetTeasers([FromQuery] bool includeSuspended, CancellationToken cancellationToken)
    {
        if (includeSuspended && !User.IsInRole(CogRoles.LinesManager) && !User.IsInRole(CogRoles.Admin))
            return Forbid();
        return Ok(await teaserService.GetTeasersAsync(includeSuspended, cancellationToken));
    }

    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(TeaserResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetTeaser(int id, CancellationToken cancellationToken)
    {
        var result = await teaserService.GetTeaserAsync(id, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : this.ErrorResult(result.Error, result.ErrorCode);
    }

    [HttpPost]
    [Authorize(Roles = "LinesManager,Admin")]
    [ProducesResponseType(typeof(TeaserResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateTeaser([FromBody] CreateTeaserRequest request, CancellationToken cancellationToken)
    {
        var result = await teaserService.CreateTeaserAsync(request, cancellationToken);
        return result.IsSuccess
            ? CreatedAtAction(nameof(GetTeaser), new { id = result.Value!.Id }, result.Value)
            : this.ErrorResult(result.Error, result.ErrorCode);
    }

    [HttpPut("{id:int}/base-offering")]
    [Authorize(Roles = "LinesManager,Admin")]
    [ProducesResponseType(typeof(TeaserResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SetBaseOffering(int id, [FromBody] SetTeaserBaseOfferingRequest request, CancellationToken cancellationToken)
    {
        var result = await teaserService.SetBaseOfferingAsync(id, request.BaseOffering, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : this.ErrorResult(result.Error, result.ErrorCode);
    }

    [HttpPut("{id:int}/suspended")]
    [Authorize(Roles = "LinesManager,Admin")]
    [ProducesResponseType(typeof(TeaserResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SetSuspended(int id, [FromBody] SetTeaserSuspendedRequest request, CancellationToken cancellationToken)
    {
        var result = await teaserService.SetSuspendedAsync(id, request.Suspended, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : this.ErrorResult(result.Error, result.ErrorCode);
    }
}
