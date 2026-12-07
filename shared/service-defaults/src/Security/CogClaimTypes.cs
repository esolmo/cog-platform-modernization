using System.Security.Claims;

namespace Cog.ServiceDefaults.Security;

/// <summary>
/// The claim names auth-service puts into every access token.
/// Read claims through <see cref="CogPrincipal"/> rather than by string literal:
/// hand-typed names ("customerId", "agentId") have caused real bugs before.
/// </summary>
public static class CogClaimTypes
{
    public const string Subject    = "sub";
    public const string LoginName  = "login_name";
    public const string UserType   = "user_type";
    public const string DomainId   = "domain_id";
    public const string Permission = "permission";
    public const string Role       = ClaimTypes.Role;
}

/// <summary>Role names seeded by auth-service (see auth-service RoleConfiguration).</summary>
public static class CogRoles
{
    public const string MasterAgent    = "MasterAgent";
    public const string Agent          = "Agent";
    public const string SubAgent       = "SubAgent";
    public const string LinesManager   = "LinesManager";
    public const string Admin          = "Admin";
    public const string CustomerWeb    = "CustomerWeb";
    public const string ReportsViewer  = "ReportsViewer";
    public const string LotteryManager = "LotteryManager";

    // Staff roles (auth-service StaffRoles; legacy LoginsRoles). Held by Employee logins.

    /// <summary>Answers players' calls and posts their wagers, for any customer (legacy BetMaker).</summary>
    public const string TicketWriter   = "TicketWriter";
    public const string Supervisor     = "Supervisor";
    public const string SuperAdmin     = "SuperAdmin";
    public const string AgentManager   = "AgentManager";
    public const string Cashier        = "Cashier";
    public const string LinesMaker     = "LinesMaker";
    public const string ReadOnly       = "ReadOnly";

    /// <summary>
    /// Held only by tokens minted by <see cref="ServiceTokenProvider"/> for service-to-service calls.
    /// Never assigned to a human user.
    /// </summary>
    public const string Service = "Service";

    /// <summary>Roles that act on behalf of an agent hierarchy.</summary>
    public static readonly IReadOnlySet<string> AgentRoles =
        new HashSet<string>(StringComparer.Ordinal) { MasterAgent, Agent, SubAgent };
}

/// <summary>
/// Permission names auth-service puts into access tokens (one <c>permission</c> claim each,
/// from the caller's roles; see auth-service PermissionConfiguration).
/// <para>
/// Staff roles (Supervisor, Cashier, AgentManager, LinesMaker, ReadOnly, ...) are editable by
/// administrators, so services authorize staff by these permissions, not by role name: see
/// <see cref="CogPrincipal.HasStaffPermission"/>.
/// </para>
/// </summary>
public static class CogPermissions
{
    public const string WagersCreate     = "Wagers.Create";
    public const string WagersRead       = "Wagers.Read";
    public const string WagersCancel     = "Wagers.Cancel";
    public const string WagersGrade      = "Wagers.Grade";
    public const string LinesRead        = "Lines.Read";
    public const string LinesWrite       = "Lines.Write";
    public const string LinesShade       = "Lines.Shade";
    public const string AccountsRead     = "Accounts.Read";
    public const string AccountsWrite    = "Accounts.Write";
    public const string AccountsDeposit  = "Accounts.Deposit";
    public const string AccountsWithdraw = "Accounts.Withdraw";
    public const string AgentsRead       = "Agents.Read";
    public const string AgentsManage     = "Agents.Manage";
    public const string ReportsView      = "Reports.View";
    public const string ReportsExport    = "Reports.Export";
    public const string UsersManage      = "Users.Manage";
    public const string RolesManage      = "Roles.Manage";
    public const string SystemConfig     = "System.Config";
    public const string LotteryManage    = "Lottery.Manage";
    public const string LotteryPlay      = "Lottery.Play";
}

/// <summary>
/// What the <c>domain_id</c> claim refers to. Agent and customer ids are separate number
/// spaces, so <c>domain_id</c> must never be interpreted without the user type.
/// </summary>
public enum CogUserType
{
    Unknown  = 0,
    Agent    = 1,
    Customer = 2,
    Employee = 3,
    Service  = 4
}
