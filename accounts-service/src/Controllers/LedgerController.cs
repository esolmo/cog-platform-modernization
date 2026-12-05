using AccountsService.Common;
using AccountsService.Models.Requests;
using AccountsService.Models.Responses;
using AccountsService.Services;
using Cog.ServiceDefaults.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AccountsService.Controllers;

/// <summary>
/// Service-to-service money movements (betting, lottery, casino). Only callers holding a
/// service token (role <c>Service</c>, minted by <see cref="IServiceTokenProvider"/>) may post.
/// </summary>
[ApiController]
[Route("api/ledger")]
[Authorize(Roles = CogRoles.Service)]
public class LedgerController(ILedgerService ledger) : ControllerBase
{
    private string Caller => User.ToCogPrincipal().AuditName;

    [HttpPost("holds")]
    public async Task<IActionResult> CreateHold([FromBody] CreateHoldRequest request, CancellationToken ct) =>
        ToActionResult(await ledger.CreateHoldAsync(request, Caller, ct));

    [HttpPost("holds/{reference}/settle")]
    public async Task<IActionResult> SettleHold(string reference, [FromBody] SettleHoldRequest request, CancellationToken ct) =>
        ToActionResult(await ledger.SettleHoldAsync(reference, request, Caller, ct));

    [HttpPost("holds/{reference}/release")]
    public async Task<IActionResult> ReleaseHold(string reference, CancellationToken ct) =>
        ToActionResult(await ledger.ReleaseHoldAsync(reference, Caller, ct));

    [HttpPost("debits")]
    public async Task<IActionResult> PostDebit([FromBody] PostLedgerEntryRequest request, CancellationToken ct) =>
        ToActionResult(await ledger.PostDebitAsync(request, Caller, ct));

    [HttpPost("credits")]
    public async Task<IActionResult> PostCredit([FromBody] PostLedgerEntryRequest request, CancellationToken ct) =>
        ToActionResult(await ledger.PostCreditAsync(request, Caller, ct));

    [HttpGet("{reference}")]
    public async Task<IActionResult> GetByReference(string reference, CancellationToken ct) =>
        ToActionResult(await ledger.GetByReferenceAsync(reference, ct));

    private IActionResult ToActionResult(Result<LedgerOperationResponse> result)
    {
        if (result.IsSuccess)
            return Ok(result.Value);

        var body = new { result.Error, result.ErrorCode };
        return result.ErrorCode switch
        {
            "NOT_FOUND"                                   => NotFound(body),
            "INSUFFICIENT_CREDIT" or "CUSTOMER_INACTIVE"  => UnprocessableEntity(body),
            "REFERENCE_CONFLICT" or "INVALID_STATE"       => Conflict(body),
            _                                             => BadRequest(body)
        };
    }
}
