using Cog.ServiceDefaults.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ReportsService.Models;
using ReportsService.Services;

namespace ReportsService.Controllers;

/// <summary>
/// Read-only reports over the legacy COGDB. Every endpoint needs the <c>CanViewReports</c>
/// permission and is further limited to the caller's own data by <see cref="IReportAccessService"/>:
/// an agent only sees its own hierarchy, never another agent's (review findings #11, #18).
/// </summary>
[ApiController]
[Route("api/reports")]
[Authorize(Policy = ReportsPolicies.CanViewReports)]
public class ReportsController(IReportsService reportsService, IReportAccessService access) : ControllerBase
{
    private CogPrincipal Caller => User.ToCogPrincipal();

    /// <summary>
    /// Wager activity for a ticket writer login over a date range.
    /// Replaces WebReports betMakerActivity.aspx + DbAccess.GetBetmakerActivity().
    /// Agents may only read their own login's activity.
    /// </summary>
    [HttpGet("wagers")]
    public async Task<IActionResult> GetWagerActivity(
        [FromQuery] string loginId,
        [FromQuery] DateTime? from,
        [FromQuery] DateTime? to,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(loginId))
            return BadRequest("loginId is required.");
        if (loginId.Length > ReportQueryRules.MaxLoginIdLength)
            return BadRequest($"loginId can be at most {ReportQueryRules.MaxLoginIdLength} characters.");
        if (from is null || to is null)
            return BadRequest("from and to are required.");
        if (ReportQueryRules.DateRangeError(from.Value, to.Value) is { } rangeError)
            return BadRequest(rangeError);
        if (!access.CanViewLoginActivity(Caller, loginId))
            return Forbid();

        var rows = await reportsService.GetWagerActivityAsync(new WagerActivityRequest(loginId, from.Value, to.Value), ct);
        return Ok(rows);
    }

    /// <summary>
    /// Changed/adjusted customer transactions for an agent hierarchy or specific customer.
    /// Replaces WebReports rptChangedTransac.aspx + DbAccess.GetChangedTransactionByPlayers().
    /// </summary>
    [HttpGet("transactions")]
    public async Task<IActionResult> GetChangedTransactions(
        [FromQuery] int agentId,
        [FromQuery] int customerId = 0,
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null,
        [FromQuery] bool includeAgentTransactions = false,
        CancellationToken ct = default)
    {
        var fromDate = from ?? DateTime.UtcNow.AddDays(-7);
        var toDate   = to ?? DateTime.UtcNow;
        if (ReportQueryRules.DateRangeError(fromDate, toDate) is { } rangeError)
            return BadRequest(rangeError);

        var allowed = customerId != 0
            ? await access.CanViewCustomerAsync(Caller, customerId, ct)
            : await access.CanViewAgentAsync(Caller, agentId, ct);
        if (!allowed)
            return Forbid();

        var request = new ChangedTransactionsRequest(agentId, customerId, fromDate, toDate, includeAgentTransactions);

        var rows = await reportsService.GetChangedTransactionsAsync(request, ct);
        return Ok(rows);
    }

    /// <summary>
    /// Search agents under a parent agent. Replaces WebReports agent search.
    /// </summary>
    [HttpGet("agents")]
    public async Task<IActionResult> SearchAgents(
        [FromQuery] int agentId,
        [FromQuery] string search = "",
        CancellationToken ct = default)
    {
        if (ReportQueryRules.SearchError(search) is { } searchError)
            return BadRequest(searchError);
        if (!await access.CanViewAgentAsync(Caller, agentId, ct))
            return Forbid();

        var rows = await reportsService.SearchAgentsAsync(new AgentSearchRequest(agentId, search), ct);
        return Ok(rows);
    }

    /// <summary>
    /// Search customers under an agent hierarchy. Replaces WebReports customer search.
    /// </summary>
    [HttpGet("customers")]
    public async Task<IActionResult> SearchCustomers(
        [FromQuery] int agentId,
        [FromQuery] string search = "",
        CancellationToken ct = default)
    {
        if (ReportQueryRules.SearchError(search) is { } searchError)
            return BadRequest(searchError);
        if (!await access.CanViewAgentAsync(Caller, agentId, ct))
            return Forbid();

        var rows = await reportsService.SearchCustomersAsync(new AgentSearchRequest(agentId, search), ct);
        return Ok(rows);
    }

    /// <summary>
    /// Package tracker report. Replaces WebReports rptPackageTracker.aspx + DAReports.PackageTracker().
    /// Spans every department and agent, so it is limited to callers with full report access.
    /// </summary>
    [HttpGet("packages")]
    public async Task<IActionResult> GetPackageTracker(
        [FromQuery] int viewDepartment = 0,
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null,
        [FromQuery] int agentDestination = 0,
        CancellationToken ct = default)
    {
        if (!access.HasFullAccess(Caller))
            return Forbid();

        var fromDate = from ?? DateTime.UtcNow.AddDays(-7);
        var toDate   = to ?? DateTime.UtcNow;
        if (ReportQueryRules.DateRangeError(fromDate, toDate) is { } rangeError)
            return BadRequest(rangeError);

        var request = new PackageTrackerRequest(viewDepartment, fromDate, toDate, agentDestination);

        var rows = await reportsService.GetPackageTrackerAsync(request, ct);
        return Ok(rows);
    }
}

public static class ReportsPolicies
{
    public const string CanViewReports = "CanViewReports";
}
