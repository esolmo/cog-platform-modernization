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

    private static CogPrincipal Build(int? userId, string login, CogUserType type, int? domainId, string role)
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

        return CogPrincipal.FromClaims(new ClaimsPrincipal(new ClaimsIdentity(claims, "test")));
    }
}
