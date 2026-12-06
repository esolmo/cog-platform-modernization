using AdminService.Services.AuthService;
using Microsoft.AspNetCore.Mvc;

namespace AdminService.Controllers;

/// <summary>HTTP status for an error code from the user and role facade (auth-service's codes pass through).</summary>
public static class ErrorResults
{
    public static int StatusFor(string? code) => code switch
    {
        AuthErrorCodes.NotFound                      => StatusCodes.Status404NotFound,
        Services.GrantGuard.Escalation               => StatusCodes.Status403Forbidden,
        AuthErrorCodes.Unavailable                   => StatusCodes.Status503ServiceUnavailable,
        AuthErrorCodes.Rejected                      => StatusCodes.Status502BadGateway,
        AuthErrorCodes.InvalidRequest
            or "PERMISSION_NOT_FOUND" or "ROLE_NOT_FOUND" => StatusCodes.Status400BadRequest,
        _                                            => StatusCodes.Status409Conflict   // DUPLICATE_LOGIN, LAST_ADMIN, DUPLICATE_ROLE, SYSTEM_ROLE, ROLE_IN_USE
    };

    public static ObjectResult ErrorResult(this ControllerBase controller, string? error, string? code) =>
        controller.StatusCode(StatusFor(code), new { error, code });
}
