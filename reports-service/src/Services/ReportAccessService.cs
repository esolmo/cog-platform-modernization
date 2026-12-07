using Cog.ServiceDefaults.Security;

namespace ReportsService.Services;

/// <summary>
/// Decides which report data a caller may read (review findings #11 and #18).
/// <list type="bullet">
/// <item>Admins, internal services and staff (Employee logins) holding <c>Reports.View</c> or
/// <c>Reports.Export</c> see everything: ReportsViewer, Supervisor, SuperAdmin, ReadOnly and
/// LinesManager, by the permissions auth-service gives their role.</item>
/// <item>Master agents and agents see their own agent hierarchy only (<c>dbo.fn_GetSubAgentHierarchyByID</c>
/// rooted at their own agent id) and their own ticket-writer activity.</item>
/// <item>Everyone else (customers, unknown user types) sees nothing.</item>
/// </list>
/// Assumes an agent token's <c>domain_id</c> is the legacy COGDB <c>idAgent</c>
/// (accounts-service keeps the legacy ids when it provisions agents).
/// </summary>
public interface IReportAccessService
{
    bool HasFullAccess(CogPrincipal caller);
    bool CanViewLoginActivity(CogPrincipal caller, string loginId);
    Task<bool> CanViewAgentAsync(CogPrincipal caller, int agentId, CancellationToken ct);
    Task<bool> CanViewCustomerAsync(CogPrincipal caller, int customerId, CancellationToken ct);
}

public sealed class ReportAccessService(IReportsService reports, ILogger<ReportAccessService> logger) : IReportAccessService
{
    public bool HasFullAccess(CogPrincipal caller) =>
        caller.HasUnrestrictedAccess
        || caller.HasStaffPermission(CogPermissions.ReportsView, CogPermissions.ReportsExport);

    public bool CanViewLoginActivity(CogPrincipal caller, string loginId) =>
        HasFullAccess(caller)
        || (caller.IsAgent && string.Equals(caller.LoginName, loginId, StringComparison.OrdinalIgnoreCase));

    public async Task<bool> CanViewAgentAsync(CogPrincipal caller, int agentId, CancellationToken ct)
    {
        if (HasFullAccess(caller)) return true;
        if (caller.AgentId is not { } ownAgentId) return Deny(caller, "agent", agentId);
        if (ownAgentId == agentId) return true;
        return await reports.IsAgentInHierarchyAsync(ownAgentId, agentId, ct) || Deny(caller, "agent", agentId);
    }

    public async Task<bool> CanViewCustomerAsync(CogPrincipal caller, int customerId, CancellationToken ct)
    {
        if (HasFullAccess(caller)) return true;
        if (caller.AgentId is not { } ownAgentId) return Deny(caller, "customer", customerId);
        return await reports.IsCustomerInHierarchyAsync(ownAgentId, customerId, ct) || Deny(caller, "customer", customerId);
    }

    private bool Deny(CogPrincipal caller, string kind, int id)
    {
        logger.LogWarning("Report access denied: {Login} ({UserType}) asked for {Kind} {Id} outside its scope",
            caller.LoginName, caller.UserType, kind, id);
        return false;
    }
}
