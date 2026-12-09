using AuthService.Configuration;
using AuthService.Models.Requests;
using AuthService.Models.Responses;
using AuthService.Services;
using Cog.ServiceDefaults.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace AuthService.Controllers;

/// <summary>
/// Sign-in addresses, for accounts-service's IP Checker. Only the services in
/// <see cref="LoginHistoryOptions.Readers"/> may ask: accounts-service decides which agent may
/// see which players.
/// </summary>
[ApiController]
[Route("api/login-history")]
[Authorize]
public class LoginHistoryController(ILoginHistory history, IOptions<LoginHistoryOptions> options) : ControllerBase
{
    /// <summary>Where each of the given customers signed in from since a moment.</summary>
    [HttpPost("customer-ips")]
    [ProducesResponseType(typeof(IReadOnlyList<CustomerLoginIpResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetCustomerLoginIps([FromBody] CustomerLoginIpsRequest request, CancellationToken ct)
    {
        var caller = User.ToCogPrincipal();
        if (!caller.IsService || !options.Value.Readers.Contains(caller.LoginName, StringComparer.Ordinal))
            return Forbid();
        if (request.CustomerIds is null)
            return BadRequest(new ProblemDetails { Title = "customerIds is required." });
        if (request.CustomerIds.Count > LoginHistory.MaxCustomers)
            return BadRequest(new ProblemDetails { Title = $"At most {LoginHistory.MaxCustomers} customers at a time." });
        return Ok(await history.GetCustomerLoginIpsAsync(request, ct));
    }
}
