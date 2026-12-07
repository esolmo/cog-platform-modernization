/**
 * What the signed-in user may do in COG Accounts. Mirrors accounts-service's AccountsPolicies:
 * agent logins (and Admin) act by role, within their own hierarchy; staff (Employee) logins act
 * on the whole book by the permissions auth-service gives their role (Cashier, AgentManager,
 * Supervisor, ReadOnly, ...). The server enforces all of this; the UI only hides what would fail.
 */

export interface AccessSubject {
  roles: readonly string[];
  permissions: readonly string[];
  userType: string | null;
}

export const PERMISSIONS = {
  accountsRead: 'Accounts.Read',
  accountsWrite: 'Accounts.Write',
  accountsDeposit: 'Accounts.Deposit',
  accountsWithdraw: 'Accounts.Withdraw',
  agentsRead: 'Agents.Read',
  agentsManage: 'Agents.Manage',
} as const;

export type TransactionCode = 'Credit' | 'Debit';

/** Cash in or out: a cashier's job. Every other type is an adjustment (Accounts.Write). */
const MONEY_MOVEMENTS = new Set(['Cash', 'Wire', 'Check', 'BankTransfer']);

const AGENT_ROLES = ['Admin', 'MasterAgent', 'Agent', 'SubAgent'];
const ADMIN_AND_MASTER_AGENTS = ['Admin', 'MasterAgent'];
/** Roles tied to one hierarchy or account: an Employee holding one gets no staff rights. */
const NON_STAFF_ROLES = ['MasterAgent', 'Agent', 'SubAgent', 'CustomerWeb'];

export interface AccountsAccess {
  /** Search every customer (Admin, MasterAgent within its tree, staff with Accounts.Read). */
  canListAllCustomers: boolean;
  /** Create customers and change their details, limits, permissions, free play and comments. */
  canManageCustomers: boolean;
  /** See the Agents pages. */
  canSeeAgents: boolean;
  /** Create, edit, move and deactivate agents; calculate and confirm distributions. */
  canManageAgents: boolean;
  /** Post at least one kind of transaction. */
  canPostTransactions: boolean;
  /** Post this code and type (staff: Deposit/Withdraw for cash movements, Write for adjustments). */
  canPost: (code: TransactionCode, type: string) => boolean;
}

export function requiredPermission(code: TransactionCode, type: string): string {
  if (!MONEY_MOVEMENTS.has(type)) return PERMISSIONS.accountsWrite;
  return code === 'Credit' ? PERMISSIONS.accountsDeposit : PERMISSIONS.accountsWithdraw;
}

export function accountsAccess({ roles, permissions, userType }: AccessSubject): AccountsAccess {
  const hasRole = (candidates: readonly string[]) => candidates.some((r) => roles.includes(r));
  // As CogPrincipal.IsStaff: an Employee holding an agent or customer role gets no staff rights.
  const isStaff = userType === 'Employee' && !hasRole(NON_STAFF_ROLES);
  const staff = (...needed: string[]) => isStaff && needed.some((p) => permissions.includes(p));

  const isAgentLogin = hasRole(AGENT_ROLES);
  const canPost = (code: TransactionCode, type: string) =>
    isAgentLogin || staff(requiredPermission(code, type));

  return {
    canListAllCustomers: hasRole(ADMIN_AND_MASTER_AGENTS) || staff(PERMISSIONS.accountsRead),
    canManageCustomers: isAgentLogin || staff(PERMISSIONS.accountsWrite),
    canSeeAgents: isAgentLogin || staff(PERMISSIONS.agentsRead, PERMISSIONS.agentsManage),
    canManageAgents: hasRole(ADMIN_AND_MASTER_AGENTS) || staff(PERMISSIONS.agentsManage),
    canPostTransactions:
      isAgentLogin ||
      staff(PERMISSIONS.accountsDeposit, PERMISSIONS.accountsWithdraw, PERMISSIONS.accountsWrite),
    canPost,
  };
}
