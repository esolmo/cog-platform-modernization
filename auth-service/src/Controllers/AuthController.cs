using AuthService.Models.Requests;
using AuthService.Models.Responses;
using AuthService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using AuthService.Extensions;
using Cog.ServiceDefaults.Security;
using Microsoft.AspNetCore.RateLimiting;

namespace AuthService.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController(IAuthService authService, ILogger<AuthController> logger) : ControllerBase
{
    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting(AuthRateLimiting.LoginPolicy)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(AuthTokenResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        var ipAddress = HttpContext.Connection.RemoteIpAddress?.ToString();
        logger.LogInformation("Login attempt for user {LoginName} from {IpAddress}", request.LoginName, ipAddress);

        var result = await authService.LoginAsync(request, ipAddress, ct);

        if (!result.IsSuccess)
        {
            logger.LogWarning("Login failed for user {LoginName} from {IpAddress}", request.LoginName, ipAddress);
            return result.ErrorCode == "ACCOUNT_LOCKED"
                ? StatusCode(StatusCodes.Status429TooManyRequests,
                    new ProblemDetails { Title = "Authentication failed", Detail = result.Error, Status = 429 })
                : Unauthorized(new ProblemDetails { Title = "Authentication failed", Detail = result.Error });
        }

        logger.LogInformation("Login succeeded for user {LoginName}", request.LoginName);
        return Ok(result.Value);
    }

    [HttpPost("refresh")]
    [AllowAnonymous]
    [EnableRateLimiting(AuthRateLimiting.LoginPolicy)]
    [ProducesResponseType(typeof(AuthTokenResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Refresh([FromBody] RefreshTokenRequest request, CancellationToken ct)
    {
        var ipAddress = HttpContext.Connection.RemoteIpAddress?.ToString();
        var result    = await authService.RefreshAsync(request.RefreshToken, ipAddress, ct);

        if (!result.IsSuccess)
            return Unauthorized(new ProblemDetails { Title = "Token refresh failed", Detail = result.Error });

        return Ok(result.Value);
    }

    [HttpPost("logout")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Logout([FromBody] RefreshTokenRequest request, CancellationToken ct)
    {
        await authService.LogoutAsync(request.RefreshToken, ct);
        return NoContent();
    }

    [HttpGet("me")]
    [Authorize]
    [ProducesResponseType(typeof(UserInfoResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetCurrentUser(CancellationToken ct)
    {
        if (User.ToCogPrincipal().UserId is not { } userId)
            return Unauthorized();

        var result = await authService.GetCurrentUserAsync(userId, ct);
        if (!result.IsSuccess) return Unauthorized();

        return Ok(result.Value);
    }
}
