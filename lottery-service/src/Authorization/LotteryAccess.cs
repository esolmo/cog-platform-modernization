using Cog.ServiceDefaults.Security;

namespace LotteryService.Authorization;

/// <summary>
/// Who runs the lottery: posts drawing results, grades tickets, sets prizes and reads any ticket.
/// Admin, services, the LotteryManager role, and staff (Employee logins) holding the
/// <c>Lottery.Manage</c> permission auth-service gives their role (e.g. SuperAdmin).
/// </summary>
public static class LotteryAccess
{
    public static bool CanManageLottery(this CogPrincipal caller) =>
        caller.HasUnrestrictedAccess
        || caller.IsInRole(CogRoles.LotteryManager)
        || caller.HasStaffPermission(CogPermissions.LotteryManage);
}
