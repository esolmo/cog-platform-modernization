using AccountsService.Authorization;
using AccountsService.Models.Requests;
using AccountsService.Services;
using Cog.ServiceDefaults.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AccountsService.Controllers;

/// <summary>
/// Every route that targets a customer (or an agent's customers) is checked against the
/// caller's hierarchy through <see cref="IAccountAccessService"/>: agents reach only customers
/// under their own agent subtree, customers reach only themselves, Admin/services reach all, and
/// staff reach every customer for what their permissions allow (<see cref="AccountsPolicies"/>).
/// Audit fields (UpdatedBy, CreatedBy, ...) are stamped from the token by AuditStampingFilter.
/// </summary>
[ApiController]
[Route("api/customers")]
[Authorize]
public class CustomersController(ICustomerService customerService, IAccountAccessService access) : ControllerBase
{
    private CogPrincipal Caller => User.ToCogPrincipal();

    private Task<bool> CanAccessCustomerAsync(int customerId, CancellationToken ct) =>
        access.CanAccessCustomerAsync(Caller, customerId, ct);

    // ─── Core CRUD ────────────────────────────────────────────────────────────

    [HttpPost]
    [Authorize(Policy = AccountsPolicies.ManageCustomers)]
    public async Task<IActionResult> CreateCustomer(
        [FromBody] CreateCustomerRequest request, CancellationToken ct)
    {
        if (!await access.CanAccessAgentAsync(Caller, request.AgentId, ct))
            return Forbid();

        var result = await customerService.CreateCustomerAsync(request, ct);
        if (!result.IsSuccess)
        {
            return result.ErrorCode switch
            {
                "DUPLICATE_LOGIN"                => Conflict(new { result.Error, result.ErrorCode }),
                "AGENT_NOT_FOUND"                => NotFound(new { result.Error, result.ErrorCode }),
                "CREDIT_LIMIT_EXCEEDS_AGENT_MAX" => BadRequest(new { result.Error, result.ErrorCode }),
                _                                => BadRequest(new { result.Error, result.ErrorCode })
            };
        }
        return CreatedAtAction(nameof(GetCustomer), new { id = result.Value!.Id }, result.Value);
    }

    /// <summary>Admins and staff see every customer; master agents only customers in their own hierarchy.</summary>
    [HttpGet]
    [Authorize(Policy = AccountsPolicies.ListCustomers)]
    public async Task<IActionResult> GetCustomers(
        [FromQuery] string? search,
        [FromQuery] int page     = 1,
        [FromQuery] int pageSize = 25,
        CancellationToken ct     = default)
    {
        var agentScope = await access.GetAccessibleAgentIdsAsync(Caller, ct);
        var result = await customerService.GetCustomersAsync(search, page, pageSize, ct, agentScope);
        return Ok(result.Value);
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetCustomer(int id, CancellationToken ct)
    {
        if (!await CanAccessCustomerAsync(id, ct)) return Forbid();

        var result = await customerService.GetCustomerByIdAsync(id, ct);
        if (!result.IsSuccess)
            return NotFound(new { result.Error, result.ErrorCode });

        return Ok(result.Value);
    }

    [HttpGet("{id:int}/balance")]
    public async Task<IActionResult> GetBalance(int id, CancellationToken ct)
    {
        if (!await CanAccessCustomerAsync(id, ct)) return Forbid();

        var result = await customerService.GetBalanceAsync(id, ct);
        if (!result.IsSuccess)
            return NotFound(new { result.Error, result.ErrorCode });

        return Ok(result.Value);
    }

    [HttpGet("by-login/{loginName}")]
    public async Task<IActionResult> GetCustomerByLogin(string loginName, CancellationToken ct)
    {
        var result = await customerService.GetCustomerByLoginAsync(loginName, ct);
        // Answer 404 for both "missing" and "not yours" so the endpoint cannot be used to
        // discover which login names exist in other hierarchies.
        if (!result.IsSuccess || !await CanAccessCustomerAsync(result.Value!.Id, ct))
            return NotFound(new { Error = $"Customer '{loginName}' not found.", ErrorCode = "NOT_FOUND" });

        return Ok(result.Value);
    }

    [HttpGet("by-agent/{agentId:int}")]
    [Authorize(Policy = AccountsPolicies.ReadAgentCustomers)]
    public async Task<IActionResult> GetCustomersByAgent(
        int agentId,
        [FromQuery] int page     = 1,
        [FromQuery] int pageSize = 25,
        CancellationToken ct     = default)
    {
        if (!await access.CanAccessAgentAsync(Caller, agentId, ct)) return Forbid();

        var result = await customerService.GetCustomersByAgentAsync(agentId, page, pageSize, ct);
        return Ok(result.Value);
    }

    [HttpPut("{id:int}")]
    [Authorize(Policy = AccountsPolicies.ManageCustomers)]
    public async Task<IActionResult> UpdateCustomer(
        int id, [FromBody] UpdateCustomerRequest request, CancellationToken ct)
    {
        if (!await CanAccessCustomerAsync(id, ct)) return Forbid();

        var result = await customerService.UpdateCustomerAsync(id, request, ct);
        if (!result.IsSuccess)
            return NotFound(new { result.Error, result.ErrorCode });

        return Ok(result.Value);
    }

    [HttpPut("{id:int}/credit-limits")]
    [Authorize(Policy = AccountsPolicies.ManageCustomers)]
    public async Task<IActionResult> UpdateCreditLimits(
        int id, [FromBody] UpdateCreditLimitRequest request, CancellationToken ct)
    {
        if (!await CanAccessCustomerAsync(id, ct)) return Forbid();

        var result = await customerService.UpdateCreditLimitsAsync(id, request, ct);
        if (!result.IsSuccess)
        {
            return result.ErrorCode switch
            {
                "NOT_FOUND"                      => NotFound(new { result.Error, result.ErrorCode }),
                "CREDIT_LIMIT_EXCEEDS_AGENT_MAX" => BadRequest(new { result.Error, result.ErrorCode }),
                _                                => BadRequest(new { result.Error, result.ErrorCode })
            };
        }
        return Ok(result.Value);
    }

    [HttpPost("{id:int}/suspend")]
    [Authorize(Policy = AccountsPolicies.ManageCustomers)]
    public async Task<IActionResult> SuspendCustomer(int id, [FromQuery] string? updatedBy, CancellationToken ct)
    {
        if (!await CanAccessCustomerAsync(id, ct)) return Forbid();

        var result = await customerService.SuspendCustomerAsync(id, updatedBy!, ct);
        if (!result.IsSuccess)
            return NotFound(new { result.Error, result.ErrorCode });

        return NoContent();
    }

    [HttpPost("{id:int}/activate")]
    [Authorize(Policy = AccountsPolicies.ManageCustomers)]
    public async Task<IActionResult> ActivateCustomer(int id, [FromQuery] string? updatedBy, CancellationToken ct)
    {
        if (!await CanAccessCustomerAsync(id, ct)) return Forbid();

        var result = await customerService.ActivateCustomerAsync(id, updatedBy!, ct);
        if (!result.IsSuccess)
            return NotFound(new { result.Error, result.ErrorCode });

        return NoContent();
    }

    // ─── Permissions (replaces BitPermission bitmask) ─────────────────────────

    [HttpGet("{id:int}/permissions")]
    public async Task<IActionResult> GetPermissions(int id, CancellationToken ct)
    {
        if (!await CanAccessCustomerAsync(id, ct)) return Forbid();

        var result = await customerService.GetPermissionsAsync(id, ct);
        if (!result.IsSuccess)
            return NotFound(new { result.Error, result.ErrorCode });

        return Ok(result.Value);
    }

    [HttpPut("{id:int}/permissions")]
    [Authorize(Policy = AccountsPolicies.ManageCustomers)]
    public async Task<IActionResult> UpdatePermissions(
        int id, [FromBody] UpdateCustomerPermissionsRequest request, CancellationToken ct)
    {
        if (!await CanAccessCustomerAsync(id, ct)) return Forbid();

        var result = await customerService.UpdatePermissionsAsync(id, request, ct);
        if (!result.IsSuccess)
            return NotFound(new { result.Error, result.ErrorCode });

        return Ok(result.Value);
    }

    // ─── Wager limits ─────────────────────────────────────────────────────────

    [HttpGet("{id:int}/wager-limits")]
    public async Task<IActionResult> GetWagerLimits(int id, CancellationToken ct)
    {
        if (!await CanAccessCustomerAsync(id, ct)) return Forbid();

        var result = await customerService.GetWagerLimitsAsync(id, ct);
        if (!result.IsSuccess)
            return NotFound(new { result.Error, result.ErrorCode });

        return Ok(result.Value);
    }

    [HttpPut("{id:int}/wager-limits")]
    [Authorize(Policy = AccountsPolicies.ManageCustomers)]
    public async Task<IActionResult> UpdateWagerLimits(
        int id, [FromBody] UpdateCustomerWagerLimitsRequest request, CancellationToken ct)
    {
        if (!await CanAccessCustomerAsync(id, ct)) return Forbid();

        var result = await customerService.UpdateWagerLimitsAsync(id, request, ct);
        if (!result.IsSuccess)
            return NotFound(new { result.Error, result.ErrorCode });

        return Ok(result.Value);
    }

    // ─── Casino limits ────────────────────────────────────────────────────────

    [HttpGet("{id:int}/casino-limits")]
    public async Task<IActionResult> GetCasinoLimits(int id, CancellationToken ct)
    {
        if (!await CanAccessCustomerAsync(id, ct)) return Forbid();

        var result = await customerService.GetCasinoLimitsAsync(id, ct);
        if (!result.IsSuccess)
            return NotFound(new { result.Error, result.ErrorCode });

        return Ok(result.Value);
    }

    [HttpPut("{id:int}/casino-limits")]
    [Authorize(Policy = AccountsPolicies.ManageCustomers)]
    public async Task<IActionResult> UpdateCasinoLimits(
        int id, [FromBody] UpdateCustomerCasinoLimitsRequest request, CancellationToken ct)
    {
        if (!await CanAccessCustomerAsync(id, ct)) return Forbid();

        var result = await customerService.UpdateCasinoLimitsAsync(id, request, ct);
        if (!result.IsSuccess)
            return NotFound(new { result.Error, result.ErrorCode });

        return Ok(result.Value);
    }

    // ─── Settle figure ────────────────────────────────────────────────────────

    [HttpPut("{id:int}/settle-figure")]
    [Authorize(Policy = AccountsPolicies.ManageCustomers)]
    public async Task<IActionResult> SetSettleFigure(
        int id, [FromBody] UpdateCustomerSettleFigureRequest request, CancellationToken ct)
    {
        if (!await CanAccessCustomerAsync(id, ct)) return Forbid();

        var result = await customerService.SetSettleFigureAsync(id, request, ct);
        if (!result.IsSuccess)
            return NotFound(new { result.Error, result.ErrorCode });

        return NoContent();
    }

    // ─── Agent reassignment ───────────────────────────────────────────────────

    [HttpPost("{id:int}/agent")]
    [Authorize(Policy = AccountsPolicies.ReassignCustomers)]
    public async Task<IActionResult> ReassignAgent(
        int id, [FromBody] ReassignCustomerAgentRequest request, CancellationToken ct)
    {
        // Both ends must be inside the caller's hierarchy: you may not pull a customer out
        // of someone else's book, nor push one into it.
        if (!await CanAccessCustomerAsync(id, ct) || !await access.CanAccessAgentAsync(Caller, request.NewAgentId, ct))
            return Forbid();

        var result = await customerService.ReassignAgentAsync(id, request, ct);
        if (!result.IsSuccess)
        {
            return result.ErrorCode switch
            {
                "NOT_FOUND"                      => NotFound(new { result.Error, result.ErrorCode }),
                "AGENT_NOT_FOUND"                => NotFound(new { result.Error, result.ErrorCode }),
                "CREDIT_LIMIT_EXCEEDS_AGENT_MAX" => BadRequest(new { result.Error, result.ErrorCode }),
                _                                => BadRequest(new { result.Error, result.ErrorCode })
            };
        }
        return Ok(result.Value);
    }

    // ─── Free play ────────────────────────────────────────────────────────────

    [HttpPost("{id:int}/free-play")]
    [Authorize(Policy = AccountsPolicies.ManageCustomers)]
    public async Task<IActionResult> AwardFreePlay(
        int id, [FromBody] AwardFreePlayRequest request, CancellationToken ct)
    {
        if (!await CanAccessCustomerAsync(id, ct)) return Forbid();

        var result = await customerService.AwardFreePlayAsync(id, request, ct);
        if (!result.IsSuccess)
            return NotFound(new { result.Error, result.ErrorCode });

        return CreatedAtAction(nameof(GetFreePlayHistory), new { id }, result.Value);
    }

    [HttpGet("{id:int}/free-play")]
    public async Task<IActionResult> GetFreePlayHistory(int id, CancellationToken ct)
    {
        if (!await CanAccessCustomerAsync(id, ct)) return Forbid();

        var result = await customerService.GetFreePlayHistoryAsync(id, ct);
        if (!result.IsSuccess)
            return NotFound(new { result.Error, result.ErrorCode });

        return Ok(result.Value);
    }

    // ─── Comments ─────────────────────────────────────────────────────────────

    [HttpPost("{id:int}/comments")]
    [Authorize(Policy = AccountsPolicies.ManageCustomers)]
    public async Task<IActionResult> AddComment(
        int id, [FromBody] AddCustomerCommentRequest request, CancellationToken ct)
    {
        if (!await CanAccessCustomerAsync(id, ct)) return Forbid();

        var result = await customerService.AddCommentAsync(id, request, ct);
        if (!result.IsSuccess)
            return NotFound(new { result.Error, result.ErrorCode });

        return CreatedAtAction(nameof(GetComments), new { id }, result.Value);
    }

    [HttpGet("{id:int}/comments")]
    public async Task<IActionResult> GetComments(
        int id,
        [FromQuery] bool includeCustomerVisible = false,
        CancellationToken ct = default)
    {
        if (!await CanAccessCustomerAsync(id, ct)) return Forbid();

        var caller = Caller;
        var result = await customerService.GetCommentsAsync(id, includeCustomerVisible || caller.IsCustomer, ct);
        if (!result.IsSuccess)
            return NotFound(new { result.Error, result.ErrorCode });

        // Customers only ever see comments their agent marked as visible to them.
        return Ok(caller.IsCustomer
            ? result.Value!.Where(c => c.VisibleToCustomer).ToList()
            : result.Value);
    }

    // ─── Batch transactions ───────────────────────────────────────────────────

    [HttpPost("batch-transactions")]
    [Authorize(Policy = AccountsPolicies.PostAdjustments)]
    public async Task<IActionResult> BatchTransactions(
        [FromBody] BatchTransactionRequest request, CancellationToken ct)
    {
        if (!await access.CanAccessCustomersAsync(Caller, request.Transactions.Select(t => t.CustomerId), ct))
            return Forbid();

        var result = await customerService.BatchTransactionAsync(request, ct);
        if (!result.IsSuccess)
        {
            return result.ErrorCode switch
            {
                "EMPTY_BATCH"           => BadRequest(new { result.Error, result.ErrorCode }),
                "CUSTOMERS_NOT_FOUND"   => NotFound(new { result.Error, result.ErrorCode }),
                "INVALID_TYPE"          => BadRequest(new { result.Error, result.ErrorCode }),
                _                       => BadRequest(new { result.Error, result.ErrorCode })
            };
        }
        return Ok(new { processed = result.Value });
    }
}
