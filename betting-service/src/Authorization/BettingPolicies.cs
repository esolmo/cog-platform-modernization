using Cog.ServiceDefaults.Security;
using P = Cog.ServiceDefaults.Security.CogPermissions;
using R = Cog.ServiceDefaults.Security.CogRoles;

namespace BettingService.Authorization;

/// <summary>
/// Endpoint policies that admit the roles each endpoint always admitted plus staff (Employee)
/// logins holding the matching auth-service permission:
/// <list type="bullet">
///   <item>LinesMaker (Lines.Write, Lines.Shade): sets spreads, moneylines and totals and any
///         agent's shades (legacy "Set and Change Lines"); it does not set up games or grade
///         them ("Setup Games" and "Grade Game" were separate legacy permissions).</item>
///   <item>Wagers.Grade (SuperAdmin): grades games and re-sends settlements.</item>
/// </list>
/// Game and sport setup keep their role lists (Admin, LinesManager): no permission names them.
/// </summary>
public static class BettingPolicies
{
    public const string SetLines   = "Betting.SetLines";
    public const string ShadeLines = "Betting.ShadeLines";
    public const string GradeGames = "Betting.GradeGames";

    public static IServiceCollection AddBettingPolicies(this IServiceCollection services)
    {
        services.AddAuthorizationBuilder()
            .AddPolicy(SetLines,   p => p.RequireRoleOrStaffPermission([R.LinesManager, R.Admin], P.LinesWrite))
            // Agents' scope (own tree, no sub-agents) is checked by IShadeAccessService.
            .AddPolicy(ShadeLines, p => p.RequireRoleOrStaffPermission(
                                            [R.LinesManager, R.Admin, R.MasterAgent, R.Agent], P.LinesShade))
            .AddPolicy(GradeGames, p => p.RequireRoleOrStaffPermission([R.Admin, R.LinesManager], P.WagersGrade));
        return services;
    }
}
