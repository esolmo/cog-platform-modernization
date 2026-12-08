using AlertsService.Hubs;
using AlertsService.Models;
using AlertsService.Services;
using Cog.ServiceDefaults.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;

namespace AlertsService.Controllers;

/// <summary>
/// REST endpoints for alert data and internal broadcast trigger.
/// Replaces POST /gd, /gc, /ac, /un, /upvip, /gcvip, /getEmail in InstantAction/ac/app.js.
/// <para>
/// Authorization (review finding #9): an agent login works only with its own agent id (the
/// token's <c>domain_id</c>); Admin and internal services may use any. Creating and
/// broadcasting alerts is for services/Admin only, and broadcasts go to the owning agent's
/// SignalR group (plus admins), never to every connection.
/// </para>
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize]
public class AlertsController(
    IAlertDataService alertDataService,
    IHubContext<AlertHub> hubContext,
    IEmailService emailService,
    ILogger<AlertsController> logger) : ControllerBase
{
    /// <summary>
    /// GET /api/alerts?agentId=1&amp;lastWagerNumber=0&amp;...
    /// Replaces POST /gd — returns action alert tickets for the agent. Legacy's refreshVip flag
    /// is not needed: the VIP list is read from the database on every call.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<AlertTicketDto>>> GetAlerts(
        [FromQuery] int agentId,
        [FromQuery] int lastWagerNumber = 0,
        [FromQuery] string typesFilter = "",
        [FromQuery] bool showSharp = true,
        [FromQuery] bool showSquare = true,
        [FromQuery] string sportsFilter = "",
        [FromQuery] decimal filterAmount = 0,
        [FromQuery] bool sendVipEmail = false,
        CancellationToken ct = default)
    {
        if (!CanUseAgent(agentId)) return Forbid();

        // VIP emails go only to the agent's configured address: a caller-supplied address
        // would turn this endpoint into an open mail relay.
        var emailAddress = sendVipEmail ? await alertDataService.GetAgentEmailAsync(agentId, ct) : null;

        var filter = new AlertFilterRequest(
            agentId, lastWagerNumber, typesFilter, showSharp, showSquare,
            sportsFilter, filterAmount, emailAddress);

        var tickets = await alertDataService.GetActionAlertsAsync(filter, ct);

        // VIP notification emails (legacy /gd). Each VIP alert is emailed once: polling again,
        // or from lastWagerNumber=0, must not resend it (or let the endpoint be used to flood a mailbox).
        if (!string.IsNullOrEmpty(emailAddress))
        {
            foreach (var ticket in tickets.Where(t => t.IsVipAlert))
            {
                if (!await alertDataService.TryClaimVipEmailAsync(ticket.Id, ct)) continue;

                await emailService.SendVipAlertEmailAsync(
                    emailAddress,
                    $"BetTicker: VIP Customer Notification — {ticket.CustomerLoginName}",
                    ticket,
                    ct);
            }
        }

        return Ok(tickets);
    }

    /// <summary>
    /// POST /api/alerts
    /// Persists a new action alert ticket.
    /// </summary>
    [HttpPost]
    [Authorize(Roles = "Admin,Service")]
    public async Task<ActionResult<AlertTicketDto>> CreateAlert(
        [FromBody] CreateAlertRequest request,
        CancellationToken ct = default)
    {
        var ticket = await alertDataService.CreateAlertAsync(request, ct);
        return StatusCode(StatusCodes.Status201Created, ticket);
    }

    /// <summary>
    /// DELETE /api/alerts/{id}
    /// Dismisses (removes) an alert ticket.
    /// </summary>
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> DismissAlert(int id, CancellationToken ct = default)
    {
        var ownerAgentId = await alertDataService.GetAlertAgentIdAsync(id, ct);
        if (ownerAgentId is null || !CanUseAgent(ownerAgentId.Value)) return NotFound();

        var dismissed = await alertDataService.DismissAlertAsync(id, ct);
        return dismissed ? NoContent() : NotFound();
    }

    /// <summary>
    /// POST /api/alerts/broadcast
    /// Internal endpoint called by betting-service when a new wager is placed.
    /// Broadcasts to all connected SignalR agents that have the customer in their hierarchy.
    /// Replaces POST /ac in legacy Node.js app.
    /// </summary>
    [HttpPost("broadcast")]
    [Authorize(Roles = "Admin,Service")]
    public async Task<IActionResult> BroadcastAlert(
        [FromBody] BroadcastAlertRequest request,
        CancellationToken ct = default)
    {
        logger.LogInformation("Broadcasting alert for agent {AgentId} ({Agent}), wager {WagerNumber}",
            request.Alert.AgentId, request.AgentLoginName, request.Alert.WagerNumber);

        await TargetFor(request.Alert.AgentId).SendAsync("alert", request.Alert, ct);
        return Ok();
    }

    /// <summary>
    /// POST /api/alerts/unalert/{customerId}
    /// Replaces POST /un — removes an alert for a customer.
    /// </summary>
    [HttpPost("unalert/{customerId:int}")]
    [Authorize(Roles = "Admin,Service")]
    public async Task<IActionResult> UnAlert(int customerId, [FromQuery] int agentId, CancellationToken ct = default)
    {
        if (agentId <= 0)
            return BadRequest(new { error = "agentId (the customer's agent) is required." });

        await TargetFor(agentId).SendAsync("unAlert", customerId, ct);
        return Ok();
    }

    /// <summary>
    /// GET /api/alerts/customers/{agentId}
    /// Replaces POST /gc — returns customer list for the agent.
    /// </summary>
    [HttpGet("customers/{agentId:int}")]
    public async Task<ActionResult<IReadOnlyList<CustomerRefDto>>> GetCustomers(
        int agentId,
        CancellationToken ct = default)
    {
        if (!CanUseAgent(agentId)) return Forbid();
        var customers = await alertDataService.GetCustomersAsync(agentId, ct);
        return Ok(customers);
    }

    /// <summary>
    /// GET /api/alerts/vip/{agentId}
    /// Replaces POST /gcvip — returns VIP customer list and notification email for the agent.
    /// </summary>
    [HttpGet("vip/{agentId:int}")]
    public async Task<ActionResult<VipSettingsDto>> GetVipSettings(
        int agentId,
        CancellationToken ct = default)
    {
        if (!CanUseAgent(agentId)) return Forbid();
        var settings = await alertDataService.GetVipSettingsAsync(agentId, ct);
        return Ok(settings);
    }

    /// <summary>
    /// PUT /api/alerts/vip
    /// Replaces POST /upvip — updates VIP customer list and notification email.
    /// </summary>
    [HttpPut("vip")]
    public async Task<IActionResult> UpdateVipSettings(
        [FromBody] UpdateVipRequest request,
        CancellationToken ct = default)
    {
        if (!CanUseAgent(request.AgentId)) return Forbid();
        await alertDataService.UpdateVipSettingsAsync(request, ct);
        return NoContent();
    }

    /// <summary>
    /// GET /api/alerts/email/{agentId}
    /// Replaces POST /getEmail — returns the agent's notification email address.
    /// </summary>
    [HttpGet("email/{agentId:int}")]
    public async Task<ActionResult<string>> GetEmail(
        int agentId,
        CancellationToken ct = default)
    {
        if (!CanUseAgent(agentId)) return Forbid();
        var email = await alertDataService.GetAgentEmailAsync(agentId, ct);
        return Ok(new { email });
    }

    /// <summary>Admin and services may act for any agent; an agent only for itself.</summary>
    private bool CanUseAgent(int agentId)
    {
        var caller = User.ToCogPrincipal();
        if (caller.HasUnrestrictedAccess || caller.AgentId == agentId) return true;

        logger.LogWarning("Alerts access denied: {Caller} ({UserType}) requested agent {AgentId}",
            caller.AuditName, caller.UserType, agentId);
        return false;
    }

    private IClientProxy TargetFor(int agentId) =>
        hubContext.Clients.Groups(AlertHub.AgentGroup(agentId), AlertHub.AdminsGroup);
}
