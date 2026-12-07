using Cog.ServiceDefaults.Security;
using P = Cog.ServiceDefaults.Security.CogPermissions;
using R = Cog.ServiceDefaults.Security.CogRoles;

namespace AccountsService.Authorization;

/// <summary>
/// Who may call which accounts-service endpoint. Each policy admits the roles the endpoint always
/// admitted (agents are then limited to their own hierarchy by IAccountAccessService) plus staff
/// (Employee) logins holding the matching auth-service permission, who act on the whole book:
/// <list type="bullet">
///   <item>Cashier (Accounts.Read, Deposit, Withdraw): finds any customer and posts deposits
///         and withdrawals (legacy "Enter Customer Transactions").</item>
///   <item>AgentManager (Accounts.*, Agents.*): customers, transactions and the agent hierarchy
///         (legacy Customer Service VIP: add/edit customers, adjustments, set up offices).</item>
///   <item>Supervisor, ReadOnly (Accounts.Read, Agents.Read): view everything, change nothing.</item>
///   <item>SuperAdmin: every permission.</item>
/// </list>
/// </summary>
public static class AccountsPolicies
{
    public const string ListCustomers       = "Accounts.ListCustomers";
    public const string ReadAgentCustomers  = "Accounts.ReadAgentCustomers";
    public const string ManageCustomers     = "Accounts.ManageCustomers";
    public const string ReassignCustomers   = "Accounts.ReassignCustomers";
    public const string PostTransactions    = "Accounts.PostTransactions";
    public const string PostAdjustments     = "Accounts.PostAdjustments";
    public const string VerifyTransactions  = "Accounts.VerifyTransactions";
    public const string ReadAgents          = "Accounts.ReadAgents";
    public const string ListAgents          = "Accounts.ListAgents";
    public const string ManageAgents        = "Accounts.ManageAgents";
    public const string ReadPositionSummary = "Accounts.ReadPositionSummary";

    private static readonly string[] AdminAndMasterAgents = [R.Admin, R.MasterAgent];
    private static readonly string[] AgentLogins          = [R.Admin, R.MasterAgent, R.Agent, R.SubAgent];

    /// <summary>Staff permissions that open a customer's account (read, change or post to it).</summary>
    internal static readonly string[] CustomerStaffPermissions =
        [P.AccountsRead, P.AccountsWrite, P.AccountsDeposit, P.AccountsWithdraw];

    /// <summary>Staff permissions that open an agent's records.</summary>
    internal static readonly string[] AgentStaffPermissions = [P.AgentsRead, P.AgentsManage];

    public static IServiceCollection AddAccountsPolicies(this IServiceCollection services)
    {
        services.AddAuthorizationBuilder()
            .AddPolicy(ListCustomers,      p => p.RequireRoleOrStaffPermission(AdminAndMasterAgents, P.AccountsRead))
            .AddPolicy(ReadAgentCustomers, p => p.RequireRoleOrStaffPermission(AgentLogins, P.AccountsRead))
            .AddPolicy(ManageCustomers,    p => p.RequireRoleOrStaffPermission(AgentLogins, P.AccountsWrite))
            .AddPolicy(ReassignCustomers,  p => p.RequireRoleOrStaffPermission(AdminAndMasterAgents, P.AccountsWrite))
            .AddPolicy(PostTransactions,   p => p.RequireRoleOrStaffPermission(AgentLogins,
                                                    P.AccountsDeposit, P.AccountsWithdraw, P.AccountsWrite))
            .AddPolicy(PostAdjustments,    p => p.RequireRoleOrStaffPermission(AgentLogins, P.AccountsWrite))
            .AddPolicy(VerifyTransactions, p => p.RequireRoleOrStaffPermission(AdminAndMasterAgents, P.AccountsWrite))
            .AddPolicy(ReadAgents,         p => p.RequireRoleOrStaffPermission([.. AgentLogins, R.Service], AgentStaffPermissions))
            .AddPolicy(ListAgents,         p => p.RequireRoleOrStaffPermission(AdminAndMasterAgents, AgentStaffPermissions))
            .AddPolicy(ManageAgents,       p => p.RequireRoleOrStaffPermission(AdminAndMasterAgents, P.AgentsManage))
            .AddPolicy(ReadPositionSummary, p => p.RequireRoleOrStaffPermission(AgentLogins, AgentStaffPermissions));
        return services;
    }
}
