using BettingService.Authorization;
using BettingService.Models.Requests;
using BettingService.Models.Responses;
using BettingService.Services;
using Cog.Domain.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BettingService.Controllers;

/// <summary>
/// Wagers. Visibility and permissions are enforced in <see cref="IWagerService"/>: customers see
/// and place their own wagers, agents those of customers in their hierarchy, Admin/services all.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize]
public class WagersController(IWagerService wagerService) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType(typeof(WagerResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> CreateWager(
        [FromBody] CreateWagerRequest request,
        CancellationToken cancellationToken)
    {
        var result = await wagerService.CreateWagerAsync(request, cancellationToken);
        if (!result.IsSuccess)
            return Failure(result.Error, result.ErrorCode);

        return CreatedAtAction(nameof(GetWager), new { id = result.Value!.Id }, result.Value);
    }

    /// <summary>
    /// The prices and to-win placing this wager now would accept (the customer's agent shade
    /// included), without placing it or holding money. Same checks and errors as placing.
    /// </summary>
    [HttpPost("quote")]
    [ProducesResponseType(typeof(WagerQuoteResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> QuoteWager(
        [FromBody] CreateWagerRequest request,
        CancellationToken cancellationToken)
    {
        var result = await wagerService.QuoteWagerAsync(request, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : Failure(result.Error, result.ErrorCode);
    }

    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(WagerResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetWager(int id, CancellationToken cancellationToken)
    {
        var result = await wagerService.GetWagerByIdAsync(id, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : Failure(result.Error, result.ErrorCode);
    }

    /// <summary>
    /// A customer's wagers, newest first. <paramref name="status"/> narrows them to the open
    /// (pending) or the settled ones; <paramref name="from"/> (inclusive) and <paramref name="to"/>
    /// (exclusive) to a period: when graded for settled wagers, when placed otherwise.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<WagerResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> GetWagers(
        [FromQuery] int customerId,
        [FromQuery] WagerListStatus? status = null,
        [FromQuery] DateTimeOffset? from = null,
        [FromQuery] DateTimeOffset? to = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        CancellationToken cancellationToken = default) =>
        ToActionResult(await wagerService.GetWagersByCustomerAsync(
            customerId, new WagerListFilter(status, from, to), page, pageSize, cancellationToken));

    [HttpGet("graded")]
    [ProducesResponseType(typeof(PagedResult<WagerResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetGradedWagers(
        [FromQuery] int? agentId = null,
        [FromQuery] int? gameId  = null,
        [FromQuery] int  page     = 1,
        [FromQuery] int  pageSize = 50,
        CancellationToken cancellationToken = default) =>
        ToActionResult(await wagerService.GetGradedWagersAsync(agentId, gameId, page, pageSize, cancellationToken));

    [HttpGet("pending")]
    [ProducesResponseType(typeof(PagedResult<WagerResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetPendingWagers(
        [FromQuery] int agentId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken cancellationToken = default) =>
        ToActionResult(await wagerService.GetPendingWagersByAgentAsync(agentId, page, pageSize, cancellationToken));

    [HttpDelete("{id:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> CancelWager(int id, CancellationToken cancellationToken)
    {
        var result = await wagerService.CancelWagerAsync(id, cancellationToken);
        return result.IsSuccess ? NoContent() : Failure(result.Error, result.ErrorCode);
    }

    /// <summary>Re-sends a graded wager's settlement to accounts-service (idempotent).</summary>
    [HttpPost("{id:int}/settle")]
    [Authorize(Policy = BettingPolicies.GradeGames)]
    public async Task<IActionResult> RetrySettlement(int id, CancellationToken cancellationToken)
    {
        var result = await wagerService.RetrySettlementAsync(id, cancellationToken);
        return result.IsSuccess ? NoContent() : Failure(result.Error, result.ErrorCode);
    }

    private IActionResult ToActionResult<T>(Result<T> result) =>
        result.IsSuccess ? Ok(result.Value) : Failure(result.Error, result.ErrorCode);

    private IActionResult Failure(string? error, string? errorCode) => this.ErrorResult(error, errorCode);
}
