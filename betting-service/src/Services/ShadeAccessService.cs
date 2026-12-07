using Cog.ServiceDefaults.Security;

namespace BettingService.Services;

public enum ShadeAccess { Allowed, Forbidden, Unavailable }

/// <summary>
/// Who may see an agent's offered lines and set its shades (legacy <c>AgICPositionManageLines.asp</c>
/// → <c>SetShadeAjax</c>, open to master agents and agents, not sub-agents).
/// <list type="bullet">
/// <item>Lines managers, Admin and services: any agent.</item>
/// <item>Staff (Employee logins): any agent, by permission: Lines.Shade to shade (a LinesMaker),
/// Lines.Read, Lines.Write or Lines.Shade to see an agent's offered lines (e.g. ReadOnly).</item>
/// <item>Master agents and agents: their own agent and the agents below it (accounts-service subtree).</item>
/// <item>Sub-agents: see their own subtree's offered lines, but set no shades.</item>
/// </list>
/// Legacy also gated agents by a per-agent "ShadeLines" permission flag; that flag was not carried
/// into accounts-service, so every master agent and agent may shade.
/// </summary>
public interface IShadeAccessService
{
    Task<ShadeAccess> CanSeeAgentLinesAsync(int agentId, CancellationToken ct);
    Task<ShadeAccess> CanShadeAsync(int agentId, CancellationToken ct);
}

public sealed class ShadeAccessService(
    ICurrentPrincipalAccessor principalAccessor,
    IBettingAccessService access,
    ILogger<ShadeAccessService> logger) : IShadeAccessService
{
    private static readonly IReadOnlySet<string> ShadingAgentRoles =
        new HashSet<string>(StringComparer.Ordinal) { CogRoles.MasterAgent, CogRoles.Agent };

    private CogPrincipal Caller => principalAccessor.Current;

    private static readonly string[] SeeLinesPermissions =
        [CogPermissions.LinesRead, CogPermissions.LinesWrite, CogPermissions.LinesShade];

    private static readonly string[] ShadePermissions = [CogPermissions.LinesShade];

    public Task<ShadeAccess> CanSeeAgentLinesAsync(int agentId, CancellationToken ct) =>
        CheckAsync(agentId, CogRoles.AgentRoles, SeeLinesPermissions, "see the lines of", ct);

    public Task<ShadeAccess> CanShadeAsync(int agentId, CancellationToken ct) =>
        CheckAsync(agentId, ShadingAgentRoles, ShadePermissions, "shade", ct);

    private async Task<ShadeAccess> CheckAsync(
        int agentId, IReadOnlySet<string> agentRoles, string[] staffPermissions, string action, CancellationToken ct)
    {
        if (Caller.HasUnrestrictedAccess || Caller.IsInRole(CogRoles.LinesManager)
            || Caller.HasStaffPermission(staffPermissions))
            return ShadeAccess.Allowed;

        if (Caller.IsAgent && agentRoles.Any(Caller.IsInRole))
        {
            var scope = await access.GetScopeAsync(Caller, ct);
            if (scope.IsUnavailable) return ShadeAccess.Unavailable;
            if (scope.CanSeeAgent(agentId)) return ShadeAccess.Allowed;
        }

        logger.LogWarning("Shade access denied: {Caller} may not {Action} agent {AgentId}", Caller.AuditName, action, agentId);
        return ShadeAccess.Forbidden;
    }
}
