using AccountsService.Authorization;
using AccountsService.Models.Requests;
using AccountsService.Services;
using Cog.ServiceDefaults.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AccountsService.Controllers;

[ApiController]
[Route("api/transactions")]
[Authorize]
public class TransactionsController(ITransactionService transactionService, IAccountAccessService access) : ControllerBase
{
    private CogPrincipal Caller => User.ToCogPrincipal();

    [HttpPost]
    [Authorize(Policy = AccountsPolicies.PostTransactions)]
    public async Task<IActionResult> CreateTransaction(
        [FromBody] CreateTransactionRequest request, CancellationToken ct)
    {
        if (!access.CanPostTransaction(Caller, request.Code, request.Type)
            || !await access.CanAccessCustomerAsync(Caller, request.CustomerId, ct))
            return Forbid();

        var result = await transactionService.CreateTransactionAsync(request, ct);
        if (!result.IsSuccess)
        {
            return result.ErrorCode switch
            {
                "NOT_FOUND"          => NotFound(new { result.Error, result.ErrorCode }),
                "CUSTOMER_INACTIVE"  => UnprocessableEntity(new { result.Error, result.ErrorCode }),
                "INSUFFICIENT_CREDIT" => UnprocessableEntity(new { result.Error, result.ErrorCode }),
                _                    => BadRequest(new { result.Error, result.ErrorCode })
            };
        }
        return CreatedAtAction(nameof(GetTransaction), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPost("batch")]
    [Authorize(Policy = AccountsPolicies.PostTransactions)]
    public async Task<IActionResult> CreateBatch(
        [FromBody] BatchCreateTransactionRequest request, CancellationToken ct)
    {
        if (request.Transactions.Count == 0)
            return BadRequest(new { error = "Batch must contain at least one transaction." });

        if (request.Transactions.Count > 200)
            return BadRequest(new { error = "Batch cannot exceed 200 transactions." });

        // Every line must be one the caller may post: a cashier's batch of deposits passes, a batch
        // that slips in one credit adjustment does not.
        if (!request.Transactions.All(t => access.CanPostTransaction(Caller, t.Code, t.Type))
            || !await access.CanAccessCustomersAsync(Caller, request.Transactions.Select(t => t.CustomerId), ct))
            return Forbid();

        var result = await transactionService.CreateBatchAsync(request, ct);
        return Ok(result);
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetTransaction(int id, CancellationToken ct)
    {
        var result = await transactionService.GetTransactionByIdAsync(id, ct);
        if (!result.IsSuccess || !await access.CanAccessCustomerAsync(Caller, result.Value!.CustomerId, ct))
            return NotFound(new { Error = $"Transaction {id} not found.", ErrorCode = "NOT_FOUND" });

        return Ok(result.Value);
    }

    /// <summary>
    /// A customer's transactions, newest first (legacy All Activity / Non-Wager Actions):
    /// <paramref name="from"/> (inclusive) and <paramref name="to"/> (exclusive) narrow them to a
    /// period; <paramref name="excludeWagers"/> leaves out the wager settlements.
    /// </summary>
    [HttpGet("by-customer/{customerId:int}")]
    public async Task<IActionResult> GetCustomerTransactions(
        int customerId,
        [FromQuery] DateTimeOffset? from = null,
        [FromQuery] DateTimeOffset? to   = null,
        [FromQuery] bool excludeWagers   = false,
        [FromQuery] int page             = 1,
        [FromQuery] int pageSize         = 25,
        CancellationToken ct             = default)
    {
        if (!await access.CanAccessCustomerAsync(Caller, customerId, ct))
            return Forbid();

        var result = await transactionService.GetTransactionsAsync(
            customerId, new TransactionListFilter(from, to, excludeWagers), page, pageSize, ct);
        if (!result.IsSuccess)
            return BadRequest(new { result.Error, result.ErrorCode });
        return Ok(result.Value);
    }

    /// <summary>
    /// The non-wager transactions of every player under an agent and its sub-agents, newest first
    /// (legacy Customer Transactions, <c>AgTransactions.asp</c>). <paramref name="from"/> is
    /// inclusive and <paramref name="to"/> exclusive, at most 93 days; <paramref name="customerId"/>
    /// keeps one player; <paramref name="categories"/> is a comma-separated list of Deposit,
    /// Withdrawal, FreePlay and Adjustment (all when left out).
    /// </summary>
    [HttpGet("by-agent/{agentId:int}")]
    public async Task<IActionResult> GetAgentTransactions(
        int agentId,
        [FromQuery] DateTimeOffset from,
        [FromQuery] DateTimeOffset to,
        [FromQuery] int? customerId   = null,
        [FromQuery] string? categories = null,
        [FromQuery] int page          = 1,
        [FromQuery] int pageSize      = 50,
        CancellationToken ct          = default)
    {
        if (!AgentTransactionFilter.TryParseCategories(categories, out var parsed))
            return BadRequest(new { Error = $"Unknown category in '{categories}'.", ErrorCode = "INVALID_REQUEST" });
        if (!await access.CanAccessAgentAsync(Caller, agentId, ct))
            return Forbid();

        var result = await transactionService.GetAgentTransactionsAsync(
            agentId, new AgentTransactionFilter(from, to, customerId, parsed), page, pageSize, ct);
        if (!result.IsSuccess)
            return result.ErrorCode == "NOT_FOUND"
                ? NotFound(new { result.Error, result.ErrorCode })
                : BadRequest(new { result.Error, result.ErrorCode });
        return Ok(result.Value);
    }

    [HttpPost("{id:int}/verify")]
    [Authorize(Policy = AccountsPolicies.VerifyTransactions)]
    public async Task<IActionResult> VerifyTransaction(
        int id, [FromQuery] string? verifiedBy, CancellationToken ct)
    {
        var existing = await transactionService.GetTransactionByIdAsync(id, ct);
        if (existing.IsSuccess && !await access.CanAccessCustomerAsync(Caller, existing.Value!.CustomerId, ct))
            return Forbid();

        var result = await transactionService.VerifyTransactionAsync(id, verifiedBy!, ct);
        if (!result.IsSuccess)
        {
            return result.ErrorCode switch
            {
                "NOT_FOUND"        => NotFound(new { result.Error, result.ErrorCode }),
                "ALREADY_VERIFIED" => Conflict(new { result.Error, result.ErrorCode }),
                _                  => BadRequest(new { result.Error, result.ErrorCode })
            };
        }
        return Ok(result.Value);
    }
}
