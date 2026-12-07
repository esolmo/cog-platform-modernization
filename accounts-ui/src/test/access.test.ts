import { describe, it, expect } from 'vitest';
import { accountsAccess, requiredPermission, type AccessSubject } from '../lib/access';

const staff = (role: string, ...permissions: string[]): AccessSubject =>
  ({ roles: [role], permissions, userType: 'Employee' });

const CASHIER = staff('Cashier', 'Accounts.Read', 'Accounts.Deposit', 'Accounts.Withdraw');
const AGENT_MANAGER = staff('AgentManager',
  'Accounts.Read', 'Accounts.Write', 'Accounts.Deposit', 'Accounts.Withdraw', 'Agents.Read', 'Agents.Manage');
const READ_ONLY = staff('ReadOnly', 'Wagers.Read', 'Lines.Read', 'Accounts.Read', 'Agents.Read', 'Reports.View');
const LINES_MAKER = staff('LinesMaker', 'Lines.Read', 'Lines.Write', 'Lines.Shade', 'Wagers.Read');

describe('requiredPermission', () => {
  it('cash movements need Deposit or Withdraw, everything else Write', () => {
    expect(requiredPermission('Credit', 'Cash')).toBe('Accounts.Deposit');
    expect(requiredPermission('Debit', 'Wire')).toBe('Accounts.Withdraw');
    expect(requiredPermission('Credit', 'CreditAdjustment')).toBe('Accounts.Write');
    expect(requiredPermission('Debit', 'FreePlay')).toBe('Accounts.Write');
  });
});

describe('accountsAccess', () => {
  it('a cashier finds every customer and posts cash, but edits nothing', () => {
    const access = accountsAccess(CASHIER);

    expect(access.canListAllCustomers).toBe(true);
    expect(access.canPostTransactions).toBe(true);
    expect(access.canPost('Credit', 'Cash')).toBe(true);
    expect(access.canPost('Debit', 'BankTransfer')).toBe(true);
    expect(access.canPost('Credit', 'CreditAdjustment')).toBe(false);
    expect(access.canManageCustomers).toBe(false);
    expect(access.canSeeAgents).toBe(false);
    expect(access.canManageAgents).toBe(false);
  });

  it('an agent manager runs customers, transactions and agents', () => {
    const access = accountsAccess(AGENT_MANAGER);

    expect(access.canManageCustomers).toBe(true);
    expect(access.canPost('Credit', 'ManualCorrection')).toBe(true);
    expect(access.canSeeAgents).toBe(true);
    expect(access.canManageAgents).toBe(true);
  });

  it('read-only staff see customers and agents and change nothing', () => {
    const access = accountsAccess(READ_ONLY);

    expect(access.canListAllCustomers).toBe(true);
    expect(access.canSeeAgents).toBe(true);
    expect(access.canManageCustomers).toBe(false);
    expect(access.canManageAgents).toBe(false);
    expect(access.canPostTransactions).toBe(false);
  });

  it('staff without accounts permissions get nothing', () => {
    const access = accountsAccess(LINES_MAKER);

    expect(access.canListAllCustomers).toBe(false);
    expect(access.canSeeAgents).toBe(false);
    expect(access.canPostTransactions).toBe(false);
  });

  it('permissions on an agent login do not make it staff', () => {
    const access = accountsAccess({ roles: ['Agent'], permissions: ['Accounts.Read', 'Agents.Manage'], userType: 'Agent' });

    expect(access.canListAllCustomers).toBe(false);
    expect(access.canManageAgents).toBe(false);
    expect(access.canManageCustomers).toBe(true);
    expect(access.canPost('Credit', 'CreditAdjustment')).toBe(true);
  });

  it('admins and master agents keep their abilities', () => {
    const admin = accountsAccess({ roles: ['Admin'], permissions: [], userType: 'Employee' });
    const master = accountsAccess({ roles: ['MasterAgent'], permissions: [], userType: 'Agent' });

    expect(admin.canListAllCustomers && admin.canManageAgents && admin.canPost('Debit', 'Reversal')).toBe(true);
    expect(master.canListAllCustomers && master.canManageAgents).toBe(true);
  });

  it('an employee who also holds an agent role is not staff', () => {
    const access = accountsAccess({ roles: ['Cashier', 'MasterAgent'], permissions: ['Accounts.Write'], userType: 'Employee' });

    expect(access.canListAllCustomers).toBe(true);   // MasterAgent: its own tree, by role
    expect(access.canPost('Credit', 'Cash')).toBe(true);
    expect(accountsAccess({ roles: ['Cashier', 'CustomerWeb'], permissions: ['Accounts.Read'], userType: 'Employee' })
      .canListAllCustomers).toBe(false);
  });
});
