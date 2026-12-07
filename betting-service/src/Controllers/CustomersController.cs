using BettingService.Models.Responses;
using BettingService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BettingService.Controllers;

/// <summary>
/// Opens a customer to take a wager for, by accounts-service id or by login (legacy BetMaker).
/// Customers see themselves, agents their own customers, ticket writers and Admin any customer.
/// </summary>
[ApiController]
[Route("api/customers")]
[Authorize]
public class CustomersController(ICustomerLookupService lookup) : ControllerBase
{
    [HttpGet("{customerId:int}")]
    [ProducesResponseType(typeof(CustomerSummaryResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> GetById(int customerId, CancellationToken cancellationToken)
    {
        var result = await lookup.GetByIdAsync(customerId, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : this.ErrorResult(result.Error, result.ErrorCode);
    }

    [HttpGet("lookup")]
    [ProducesResponseType(typeof(CustomerSummaryResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> GetByLogin([FromQuery] string? login, CancellationToken cancellationToken)
    {
        var result = await lookup.GetByLoginAsync(login ?? string.Empty, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : this.ErrorResult(result.Error, result.ErrorCode);
    }
}
