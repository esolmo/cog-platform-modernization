using System.Security.Claims;
using Cog.ServiceDefaults.Security;

namespace AccountsService.Tests.Unit;

/// <summary>Builds <see cref="CogPrincipal"/>s shaped like the tokens auth-service issues.</summary>
internal static class TestPrincipals
{
    public static CogPrincipal Admin() => Build(99, "admin", CogUserType.Employee, null, CogRoles.Admin);

    public static CogPrincipal Service() => Build(null, "betting-service", CogUserType.Service, null, CogRoles.Service);

    public static CogPrincipal Agent(int agentId, string role = CogRoles.Agent) =>
        Build(500 + agentId, $"agent{agentId}", CogUserType.Agent, agentId, role);

    public static CogPrincipal Customer(int customerId) =>
        Build(900 + customerId, $"player{customerId}", CogUserType.Customer, customerId, CogRoles.CustomerWeb);

    /// <summary>An employee without Admin, e.g. a lines manager: no access to accounts.</summary>
    public static CogPrincipal Employee() => Build(77, "lines", CogUserType.Employee, null, CogRoles.LinesManager);

    /// <summary>A staff login with the permissions auth-service gives its role (auth-service StaffRoles).</summary>
    public static CogPrincipal Staff(string role, params string[] permissions) =>
        Build(78, role.ToLowerInvariant(), CogUserType.Employee, null, role, permissions);

    public static CogPrincipal Cashier() => Staff(CogRoles.Cashier,
        CogPermissions.AccountsRead, CogPermissions.AccountsDeposit, CogPermissions.AccountsWithdraw);

    public static CogPrincipal AgentManager() => Staff(CogRoles.AgentManager,
        CogPermissions.AccountsRead, CogPermissions.AccountsWrite, CogPermissions.AccountsDeposit,
        CogPermissions.AccountsWithdraw, CogPermissions.AgentsRead, CogPermissions.AgentsManage, CogPermissions.WagersRead);

    public static CogPrincipal ReadOnly() => Staff(CogRoles.ReadOnly,
        CogPermissions.WagersRead, CogPermissions.LinesRead, CogPermissions.AccountsRead,
        CogPermissions.AgentsRead, CogPermissions.ReportsView);

    /// <summary>An agent login: its token carries permissions too, but they cover its own hierarchy only.</summary>
    public static CogPrincipal AgentWithPermissions(int agentId, params string[] permissions) =>
        Build(500 + agentId, $"agent{agentId}", CogUserType.Agent, agentId, CogRoles.Agent, permissions);

    private static CogPrincipal Build(
        int? userId, string login, CogUserType type, int? domainId, string role, params string[] permissions)
    {
        var claims = new List<Claim>
        {
            new(CogClaimTypes.Subject,   userId?.ToString() ?? $"service:{login}"),
            new(CogClaimTypes.LoginName, login),
            new(CogClaimTypes.UserType,  ((int)type).ToString()),
            new(CogClaimTypes.Role,      role)
        };
        if (domainId is not null)
            claims.Add(new Claim(CogClaimTypes.DomainId, domainId.Value.ToString()));
        claims.AddRange(permissions.Select(p => new Claim(CogClaimTypes.Permission, p)));

        return CogPrincipal.FromClaims(new ClaimsPrincipal(new ClaimsIdentity(claims, "test")));
    }
}
