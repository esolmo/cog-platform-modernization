using System.Security.Claims;
using Cog.ServiceDefaults.Security;

namespace ReportsService.Tests.Unit;

/// <summary>Claims principals shaped like the tokens auth-service issues.</summary>
internal static class TestUsers
{
    public static ClaimsPrincipal ReportsViewer() => Build("reportsviewer", CogUserType.Employee, null, CogRoles.ReportsViewer);
    public static ClaimsPrincipal Admin()         => Build("admin", CogUserType.Employee, null, CogRoles.Admin);
    public static ClaimsPrincipal Service()       => Build("betting-service", CogUserType.Service, null, CogRoles.Service);
    public static ClaimsPrincipal Agent(int agentId, string? login = null) =>
        Build(login ?? $"agent{agentId}", CogUserType.Agent, agentId, CogRoles.Agent);
    public static ClaimsPrincipal Customer(int customerId) =>
        Build($"player{customerId}", CogUserType.Customer, customerId, CogRoles.CustomerWeb);
    public static ClaimsPrincipal Staff(string role, string? login = null) =>
        Build(login ?? role.ToLowerInvariant(), CogUserType.Employee, null, role);
    public static ClaimsPrincipal MasterAgent(int agentId) =>
        Build($"master{agentId}", CogUserType.Agent, agentId, CogRoles.MasterAgent);
    /// <summary>An employee without ReportsViewer, e.g. a lines manager.</summary>
    public static ClaimsPrincipal LinesManager()  => Build("lines", CogUserType.Employee, null, CogRoles.LinesManager);

    private static ClaimsPrincipal Build(string login, CogUserType type, int? domainId, string role)
    {
        var claims = new List<Claim>
        {
            new(CogClaimTypes.Subject,    "1"),
            new(CogClaimTypes.LoginName,  login),
            new(CogClaimTypes.UserType,   type.ToString()),
            new(CogClaimTypes.Role,       role),
            new(CogClaimTypes.Permission, "Reports.View")
        };
        if (domainId is not null)
            claims.Add(new Claim(CogClaimTypes.DomainId, domainId.Value.ToString()));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
    }
}
