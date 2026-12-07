using Cog.ServiceDefaults.Security;
using P = Cog.ServiceDefaults.Security.CogPermissions;
using R = Cog.ServiceDefaults.Security.CogRoles;

namespace ReportsService.Tests;

/// <summary>
/// The permission claims auth-service puts in a token for each role (auth-service
/// RolePermissionConfiguration and the StaffRoles migration), so test tokens look like real ones:
/// agent and customer tokens carry permissions too, which must never widen their scope.
/// </summary>
internal static class AuthServiceRolePermissions
{
    private static readonly string[] Everything =
    [
        P.WagersCreate, P.WagersRead, P.WagersCancel, P.WagersGrade, P.LinesRead, P.LinesWrite, P.LinesShade,
        P.AccountsRead, P.AccountsWrite, P.AccountsDeposit, P.AccountsWithdraw, P.AgentsRead, P.AgentsManage,
        P.ReportsView, P.ReportsExport, P.UsersManage, P.RolesManage, P.SystemConfig, P.LotteryManage, P.LotteryPlay,
    ];

    private static readonly Dictionary<string, string[]> ByRole = new(StringComparer.Ordinal)
    {
        [R.Admin]          = Everything[..18],
        [R.MasterAgent]    = Everything[..15],
        [R.Agent]          = [P.WagersCreate, P.WagersRead, P.WagersCancel, P.LinesRead, P.AccountsRead,
                              P.AccountsWrite, P.AccountsDeposit, P.AccountsWithdraw, P.AgentsRead, P.ReportsView],
        [R.SubAgent]       = [P.WagersCreate, P.WagersRead, P.LinesRead, P.AccountsRead],
        [R.LinesManager]   = [P.LinesRead, P.LinesWrite, P.LinesShade, P.ReportsView, P.ReportsExport],
        [R.CustomerWeb]    = [P.WagersCreate, P.WagersRead, P.LinesRead, P.LotteryPlay],
        [R.ReportsViewer]  = [P.ReportsView, P.ReportsExport],
        [R.LotteryManager] = [P.LotteryManage],
        [R.SuperAdmin]     = Everything,
        [R.Supervisor]     = [P.WagersRead, P.LinesRead, P.AccountsRead, P.AgentsRead, P.ReportsView, P.ReportsExport],
        [R.TicketWriter]   = [P.WagersCreate, P.WagersRead, P.LinesRead, P.AccountsRead],
        [R.AgentManager]   = [P.AccountsRead, P.AccountsWrite, P.AccountsDeposit, P.AccountsWithdraw,
                              P.AgentsRead, P.AgentsManage, P.WagersRead],
        [R.Cashier]        = [P.AccountsRead, P.AccountsDeposit, P.AccountsWithdraw],
        [R.LinesMaker]     = [P.LinesRead, P.LinesWrite, P.LinesShade, P.WagersRead],
        [R.ReadOnly]       = [P.WagersRead, P.LinesRead, P.AccountsRead, P.AgentsRead, P.ReportsView],
    };

    /// <summary>The role's permissions; none for a role auth-service does not seed (e.g. Service).</summary>
    public static IEnumerable<string> For(IEnumerable<string> roles) =>
        roles.SelectMany(r => ByRole.GetValueOrDefault(r, [])).Distinct();
}
