using Microsoft.AspNetCore.Mvc;

namespace BettingService.Controllers;

/// <summary>
/// One mapping from service error codes to HTTP statuses, shared by the controllers.
/// Answers are ProblemDetails with the error message as title and the code as detail.
/// </summary>
public static class ErrorCodeResults
{
    public static int StatusFor(string? errorCode) => errorCode switch
    {
        "NOT_FOUND"            => StatusCodes.Status404NotFound,
        "FORBIDDEN"            => StatusCodes.Status403Forbidden,
        "INSUFFICIENT_CREDIT" or "CUSTOMER_INACTIVE" or "LIMIT_EXCEEDED" or "BELOW_MINIMUM"
            or "TEASER_NOT_OFFERED" or "TEASER_LEG_COUNT" or "TEASER_LEG_NOT_ALLOWED"
            or "GAME_STARTED" or "GAME_OFFLINE" or "MARKET_NOT_OFFERED" or "LEDGER_REJECTED"
            or "AGENT_NOT_FOUND" or "SAME_GAME" or "HAS_WAGERS" or "MISSING_SCORES"
                               => StatusCodes.Status422UnprocessableEntity,
        "IDEMPOTENCY_KEY_REUSED" or "INVALID_STATE" or "DUPLICATE_NAME" or "DUPLICATE_CODE" or "CONFLICT"
            or "ALREADY_GRADED"
                               => StatusCodes.Status409Conflict,
        "ACCOUNTS_UNAVAILABLE" => StatusCodes.Status503ServiceUnavailable,
        _                      => StatusCodes.Status400BadRequest
    };

    public static IActionResult ErrorResult(this ControllerBase controller, string? error, string? errorCode) =>
        controller.Problem(title: error, detail: errorCode, statusCode: StatusFor(errorCode));
}
