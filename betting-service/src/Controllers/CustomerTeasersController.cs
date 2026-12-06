using BettingService.Models.Requests;
using BettingService.Models.Responses;
using BettingService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BettingService.Controllers;

/// <summary>
/// The teasers one customer is offered (legacy <c>CustTeaser</c>): the customer, its agents and
/// Admin can look; its agents and Admin change them. A customer without a list of its own gets
/// the base offering. <c>customerId</c> is an accounts-service id.
/// </summary>
[ApiController]
[Route("api/customers/{customerId:int}/teasers")]
[Authorize]
public class CustomerTeasersController(ITeaserService teaserService) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(CustomerTeasersResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Get(int customerId, CancellationToken cancellationToken)
    {
        var result = await teaserService.GetCustomerTeasersAsync(customerId, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : this.ErrorResult(result.Error, result.ErrorCode);
    }

    /// <summary>Offers the customer exactly these teasers (an empty list offers none).</summary>
    [HttpPut]
    [Authorize(Roles = "Admin,MasterAgent,Agent,SubAgent")]
    [ProducesResponseType(typeof(CustomerTeasersResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Set(int customerId, [FromBody] SetCustomerTeasersRequest request, CancellationToken cancellationToken)
    {
        var result = await teaserService.SetCustomerTeasersAsync(customerId, request, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : this.ErrorResult(result.Error, result.ErrorCode);
    }

    /// <summary>Removes the customer's own list: it gets the base offering again.</summary>
    [HttpDelete]
    [Authorize(Roles = "Admin,MasterAgent,Agent,SubAgent")]
    [ProducesResponseType(typeof(CustomerTeasersResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Clear(int customerId, CancellationToken cancellationToken)
    {
        var result = await teaserService.ClearCustomerTeasersAsync(customerId, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : this.ErrorResult(result.Error, result.ErrorCode);
    }
}
