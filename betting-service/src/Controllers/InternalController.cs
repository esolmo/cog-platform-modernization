using BettingService.Data;
using BettingService.Models.Requests;
using Cog.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BettingService.Controllers;

[ApiController]
[Route("api/internal")]
[Authorize(Roles = "Admin,Service")]  // accounts-service provisions with its service token
public class InternalController(BettingDbContext db, ILogger<InternalController> logger) : ControllerBase
{
    /// <summary>
    /// Creates an agent, or brings an existing one's parent in line with accounts-service
    /// (which owns the tree). The parent is matched by <b>login name</b>: the two services
    /// have different ids (review finding #20, phase 0).
    /// </summary>
    [HttpPost("agents")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> ProvisionAgent(
        [FromBody] ProvisionAgentRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.LoginName))
            return BadRequest(new { error = "loginName is required." });

        Agent? parent = null;
        if (!string.IsNullOrWhiteSpace(request.ParentLoginName))
        {
            parent = await db.Agents.FirstOrDefaultAsync(a => a.LoginName == request.ParentLoginName, ct);
            if (parent is null)
            {
                // Creating it without a parent would hide it from its master agent; refuse so the
                // caller reports the failure and the agent can be provisioned once the parent exists.
                logger.LogWarning("Cannot provision agent {LoginName}: parent '{ParentLogin}' not provisioned in betting-service.",
                    request.LoginName, request.ParentLoginName);
                return UnprocessableEntity(new
                {
                    errorCode = "PARENT_NOT_PROVISIONED",
                    error = $"Parent agent '{request.ParentLoginName}' not provisioned yet."
                });
            }
        }

        var existing = await db.Agents.FirstOrDefaultAsync(a => a.LoginName == request.LoginName, ct);
        if (existing is not null)
        {
            if (parent?.Id == existing.Id)
                return UnprocessableEntity(new { errorCode = "INVALID_PARENT", error = "An agent cannot be its own parent." });

            if (existing.ParentAgentId != parent?.Id)
            {
                logger.LogWarning("Agent {LoginName} parent corrected in betting-service: {OldParentId} -> {NewParentId} ({ParentLogin}).",
                    existing.LoginName, existing.ParentAgentId, parent?.Id, request.ParentLoginName);
                existing.ParentAgentId = parent?.Id;
                existing.UpdatedAt     = DateTime.UtcNow;
                await db.SaveChangesAsync(ct);
                return Ok(new { existing.Id, message = "parent updated" });
            }

            return Ok(new { existing.Id, message = "already exists" });
        }

        var agent = new Agent
        {
            LoginName     = request.LoginName,
            PasswordHash  = "*",
            Name          = request.Name ?? request.LoginName,
            ParentAgentId = parent?.Id,
            AgentType     = request.AgentType,
            IsActive      = true,
            CreatedAt     = DateTime.UtcNow,
        };

        db.Agents.Add(agent);
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Provisioned agent {LoginName} (Id={Id}, parent {ParentLogin}) in betting-service.",
            agent.LoginName, agent.Id, request.ParentLoginName);
        return Ok(new { agent.Id });
    }

    [HttpPost("customers")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ProvisionCustomer(
        [FromBody] ProvisionCustomerRequest request, CancellationToken ct)
    {
        if (await db.Customers.AnyAsync(c => c.LoginName == request.LoginName, ct))
        {
            logger.LogInformation("Customer {LoginName} already exists in betting-service — skipping.", request.LoginName);
            return Ok(new { message = "already exists" });
        }

        var agent = await db.Agents.FirstOrDefaultAsync(a => a.LoginName == request.AgentLoginName, ct);
        if (agent is null)
        {
            logger.LogWarning("Cannot provision customer {LoginName}: agent '{AgentLogin}' not found in betting-service.",
                request.LoginName, request.AgentLoginName);
            return BadRequest(new { error = $"Agent '{request.AgentLoginName}' not provisioned yet." });
        }

        var customer = new Customer
        {
            LoginName    = request.LoginName,
            PasswordHash = "*",
            FirstName    = request.LoginName,
            LastName     = request.LoginName,
            Email        = request.Email,
            Phone        = request.Phone,
            AgentId      = agent.Id,
            Status       = CustomerStatus.Active,
            CreatedAt    = DateTime.UtcNow,
            Balance = new CustomerBalance
            {
                CreditLimit  = request.CreditLimit,
                LastUpdated  = DateTime.UtcNow,
            },
            Limits = new CustomerLimits
            {
                MaxWagerStraight = request.MaxStraightWager,
                MaxWagerParlay   = request.MaxParlayWager,
                MaxWagerTeaser   = request.MaxTeaserWager,
                MaxWagerIfBet    = request.MaxIfBetWager,
                MinWager         = request.MinWager,
            },
        };

        db.Customers.Add(customer);
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Provisioned customer {LoginName} (Id={Id}) under agent {AgentLogin} in betting-service.",
            customer.LoginName, customer.Id, agent.LoginName);
        return Ok(new { customer.Id });
    }
}
