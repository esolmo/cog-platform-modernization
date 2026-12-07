using Cog.ServiceDefaults.Security;
using LotteryService.Models;
using LotteryService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LotteryService.Controllers;

/// <summary>
/// Ticket purchase and lookup. Only customer logins buy tickets; the customer id is the
/// token's <c>domain_id</c>, read only when <c>user_type</c> is Customer (review finding #10).
/// </summary>
[ApiController]
[Route("api/lottery/tickets")]
[Authorize]
public class TicketsController(ILotteryService lotteryService) : ControllerBase
{
    private CogPrincipal Caller => User.ToCogPrincipal();

    [HttpPost]
    public async Task<IActionResult> Purchase([FromBody] PurchaseRequest request, CancellationToken ct)
    {
        if (Caller.CustomerId is not { } customerId)
            return Problem(title: "Only customer logins can buy lottery tickets.", statusCode: StatusCodes.Status403Forbidden);

        // The customer's agent is not part of the token; tickets carry 0 and reports join on the customer.
        var result = await lotteryService.PurchaseTicketAsync(customerId, agentId: 0, request, ct);
        if (!result.IsSuccess)
        {
            return result.ErrorCode switch
            {
                "DRAWING_NOT_FOUND"    => NotFound(new { error = result.Error, code = result.ErrorCode }),
                "DRAWING_EXPIRED" or "SALES_CLOSED" or "PLAY_DATE_MISMATCH" or "DATE_OUT_OF_RANGE"
                    or "INSUFFICIENT_BALANCE" or "LEDGER_REJECTED"
                                       => UnprocessableEntity(new { error = result.Error, code = result.ErrorCode }),
                "ACCOUNTS_UNAVAILABLE" => StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = result.Error, code = result.ErrorCode }),
                _                      => BadRequest(new { error = result.Error, code = result.ErrorCode })
            };
        }

        return CreatedAtAction(nameof(GetTicket), new { id = result.Value!.Id }, result.Value);
    }

    /// <summary>Customers see their own tickets; Admin, LotteryManager and services see all.</summary>
    [HttpGet("{id:long}")]
    public async Task<IActionResult> GetTicket(long id, CancellationToken ct)
    {
        var caller = Caller;
        int? owner;
        if (caller.HasUnrestrictedAccess || caller.IsInRole(CogRoles.LotteryManager))
            owner = null;
        else if (caller.CustomerId is { } customerId)
            owner = customerId;
        else
            return NotFound();

        var ticket = await lotteryService.GetTicketAsync(id, owner, ct);
        return ticket is null ? NotFound() : Ok(ticket);
    }

    [HttpGet("my")]
    public async Task<IActionResult> GetMyTickets(
        [FromQuery] DateTime? from,
        [FromQuery] DateTime? to,
        CancellationToken ct)
    {
        if (Caller.CustomerId is not { } customerId)
            return Ok(Array.Empty<TicketDto>());

        var tickets = await lotteryService.GetCustomerTicketsAsync(customerId, from, to, ct);
        return Ok(tickets);
    }

    /// <summary>
    /// Expands picks (e.g. boxed permutations) for the request's drawing without buying.
    /// POST: it carries a body.
    /// </summary>
    [HttpPost("preview")]
    public async Task<IActionResult> PreviewPicks([FromBody] PurchaseRequest request, CancellationToken ct)
    {
        var result = await lotteryService.PreviewPicksAsync(request, ct);
        if (result.IsSuccess) return Ok(result.Value);
        return result.ErrorCode == "DRAWING_NOT_FOUND"
            ? NotFound(new { error = result.Error, code = result.ErrorCode })
            : BadRequest(new { error = result.Error, code = result.ErrorCode });
    }
}
