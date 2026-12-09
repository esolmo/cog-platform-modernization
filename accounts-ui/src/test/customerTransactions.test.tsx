import { describe, it, expect, vi, beforeEach } from 'vitest';
import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import * as betting from '../api/bettingApi';
import * as accounts from '../api/accountsApi';
import CustomerTransactionsPage, { PAGE_SIZE } from '../pages/reports/CustomerTransactionsPage';
import { asPeriodKey, periodRange } from '../lib/agentTransactions';
import { weekAt } from '../lib/weeks';
import type { AgentTransaction, AgentTransactionsPage } from '../types/accounts';
import type { WeeklyFigures } from '../types/reports';
import { httpError, makeAgent, renderAt, signIn } from './helpers';

vi.mock('../api/bettingApi');
vi.mock('../api/accountsApi');
const mockedBetting = vi.mocked(betting);
const mockedAccounts = vi.mocked(accounts);

function txn(overrides: Partial<AgentTransaction> = {}): AgentTransaction {
  return {
    id: 1, customerId: 11, code: 'Credit', type: 'Wire', amount: 500, balanceBefore: 0, balanceAfter: 500,
    description: 'Wire in', enteredBy: 'cashier', isVerified: true, transactionDate: '2026-12-08T15:00:00Z',
    customerLoginName: 'amy', agentId: 2, agentLoginName: 'DEMOAG1', category: 'Deposit', ...overrides,
  };
}

const PAGE: AgentTransactionsPage = {
  items: [
    txn({ id: 2, customerId: 12, code: 'Debit', type: 'Cash', amount: 200, balanceAfter: -200, customerLoginName: 'bob', category: 'Withdrawal', description: undefined }),
    txn(),
  ],
  totalCount: 2, page: 1, pageSize: PAGE_SIZE, totalCredits: 500, totalDebits: 200,
};

const FIGURES: WeeklyFigures = {
  from: '', to: '', timeZone: 'UTC', days: [], dayTotals: [], total: -1234, pendingRisk: 0,
  players: [
    { customerId: 11, loginName: 'amy', agentId: 2, days: [], total: -1234, settledCount: 3, pendingRisk: 0, pendingCount: 0 },
    { customerId: 12, loginName: 'bob', agentId: 2, days: [], total: 0, settledCount: 0, pendingRisk: 10, pendingCount: 1 },
  ],
};

const HIERARCHY = {
  id: 1, loginName: 'master01', agentType: 'Master', level: 0,
  children: [{ id: 2, loginName: 'DEMOAG1', agentType: 'Agent', level: 1, children: [] }],
};

const renderPage = (at = '/reports/customer-transactions') =>
  renderAt(<CustomerTransactionsPage />, { path: '/reports/customer-transactions', at });

beforeEach(() => {
  vi.resetAllMocks();
  signIn({ roles: ['MasterAgent'], loginName: 'master01', agentId: 1 });
  mockedAccounts.getAgentTransactions.mockResolvedValue(PAGE);
  mockedAccounts.getAgentHierarchy.mockResolvedValue(HIERARCHY);
  mockedAccounts.getAgentMakeup.mockResolvedValue({ agentId: 1, agentLoginName: 'master01', currentMakeup: 2500 });
  mockedBetting.getWeeklyFigures.mockResolvedValue(FIGURES);
});

describe('CustomerTransactionsPage', () => {
  it("lists this week's transactions of the agent's players, with totals and the header figures", async () => {
    renderPage();

    const rows = await screen.findAllByTestId('transaction-row');
    const week = weekAt(0);
    expect(mockedAccounts.getAgentTransactions).toHaveBeenCalledWith(1, {
      from: week.start, to: week.end, customerId: undefined, categories: [], page: 1, pageSize: PAGE_SIZE,
    });
    expect(within(rows[0]!).getAllByRole('cell').slice(1).map((c) => c.textContent)).toEqual(
      ['bob', 'DEMOAG1', 'Withdrawals · Cash', '', 'cashier', '', '$200.00', '-$200.00'],
    );
    expect(within(rows[1]!).getAllByRole('cell')[3]).toHaveTextContent('Deposits · Wire');
    expect(screen.getByTestId('transaction-totals')).toHaveTextContent('2 transactions · net $300.00$500.00$200.00');

    expect(await screen.findByTestId('header-agent')).toHaveTextContent('master01');
    await waitFor(() => expect(screen.getByTestId('header-week-total')).toHaveTextContent('-$1,234'));
    expect(screen.getByTestId('header-week-players')).toHaveTextContent('1');
    await waitFor(() => expect(screen.getByTestId('header-makeup')).toHaveTextContent('$2,500'));
    expect(mockedBetting.getWeeklyFigures).toHaveBeenCalledWith(expect.objectContaining({ agentId: 1, from: week.start }));
  });

  it('narrows to an agent, a period, kinds and a player, all in the address, back on page one', async () => {
    const user = userEvent.setup();
    renderPage('/reports/customer-transactions?page=3');
    await screen.findAllByTestId('transaction-row');

    await user.selectOptions(await screen.findByRole('combobox', { name: 'Agent' }), 'DEMOAG1');
    await user.selectOptions(screen.getByRole('combobox', { name: 'Period' }), 'Last 30 days');
    await user.click(screen.getByRole('checkbox', { name: 'Withdrawals' }));
    await user.click(screen.getByRole('checkbox', { name: 'Deposits' }));
    await user.click(await screen.findByRole('button', { name: 'bob' }));

    expect(screen.getByTestId('location')).toHaveTextContent(
      '/reports/customer-transactions?agent=2&period=30-days&types=Withdrawal%2CDeposit&player=12');
    const range = periodRange('30-days');
    await waitFor(() => expect(mockedAccounts.getAgentTransactions).toHaveBeenLastCalledWith(2, {
      from: range.start, to: range.end, customerId: 12, categories: ['Deposit', 'Withdrawal'], page: 1, pageSize: PAGE_SIZE,
    }));
    expect(screen.getByRole('button', { name: 'Player: bob ✕' })).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Player: bob ✕' }));
    await user.click(screen.getByRole('checkbox', { name: 'Withdrawals' }));
    await user.click(screen.getByRole('checkbox', { name: 'Deposits' }));
    await user.selectOptions(screen.getByRole('combobox', { name: 'Period' }), 'This week');
    expect(screen.getByTestId('location')).toHaveTextContent('/reports/customer-transactions?agent=2');
  });

  it('pages through long lists', async () => {
    const user = userEvent.setup();
    mockedAccounts.getAgentTransactions.mockResolvedValue({ ...PAGE, totalCount: 120 });
    renderPage();

    expect(await screen.findByTestId('page-label')).toHaveTextContent('Page 1 of 3');
    expect(screen.getByRole('button', { name: '‹ Previous' })).toBeDisabled();
    await user.click(screen.getByRole('button', { name: 'Next ›' }));
    await user.click(screen.getByRole('button', { name: 'Next ›' }));
    expect(screen.getByTestId('location')).toHaveTextContent('?page=3');
    await waitFor(() => expect(mockedAccounts.getAgentTransactions).toHaveBeenLastCalledWith(1, expect.objectContaining({ page: 3 })));
    expect(screen.getByRole('button', { name: 'Next ›' })).toBeDisabled();
    await user.click(screen.getByRole('button', { name: '‹ Previous' }));
    await user.click(screen.getByRole('button', { name: '‹ Previous' }));
    expect(screen.getByTestId('location')).toHaveTextContent(/customer-transactions$/);
  });

  it('says when there is nothing in the period, and shows N/A for no makeup', async () => {
    mockedAccounts.getAgentTransactions.mockResolvedValue({ ...PAGE, items: [], totalCount: 0, totalCredits: 0, totalDebits: 0 });
    mockedAccounts.getAgentMakeup.mockResolvedValue({ agentId: 1, agentLoginName: 'master01', currentMakeup: 0 });
    renderPage('/reports/customer-transactions?player=77&period=bogus');

    expect(await screen.findByText('No transactions in this period.')).toBeInTheDocument();
    expect(screen.getByTestId('transaction-totals')).toHaveTextContent('0 transactions');
    expect(screen.getByRole('button', { name: 'Player: Player #77 ✕' })).toBeInTheDocument();
    await waitFor(() => expect(screen.getByTestId('header-makeup')).toHaveTextContent('N/A'));
    expect(mockedAccounts.getAgentTransactions).toHaveBeenCalledWith(1, expect.objectContaining({ customerId: 77, from: weekAt(0).start }));
  });

  it('says why the transactions or the header figures cannot be loaded', async () => {
    mockedAccounts.getAgentTransactions.mockRejectedValue(httpError(403, { title: 'Not your agent.' }));
    mockedAccounts.getAgentMakeup.mockRejectedValue(httpError(500));
    mockedBetting.getWeeklyFigures.mockRejectedValue(httpError(503));
    renderPage('/reports/customer-transactions?agent=9');

    expect(await screen.findByRole('alert')).toHaveTextContent('Not your agent.');
    await waitFor(() => expect(screen.getByTestId('header-makeup')).toHaveTextContent('n/a'));
    expect(screen.getByTestId('header-agent')).toHaveTextContent('Agent #9');
    await waitFor(() => expect(screen.getByTestId('header-week-total')).toHaveTextContent('n/a'));
    expect(screen.getByTestId('header-week-players')).toHaveTextContent('n/a');
  });

  it('asks staff to choose an agent first', async () => {
    const user = userEvent.setup();
    signIn({ roles: ['Admin'], userType: 'Employee', permissions: ['Accounts.Read'], agentId: null });
    mockedAccounts.listAgents.mockResolvedValue([makeAgent({ id: 2, loginName: 'DEMOAG1' }), makeAgent({ id: 5, loginName: 'DEMOAG5' })]);
    renderPage();

    expect(screen.getByText("Choose an agent to see its players' transactions.")).toBeInTheDocument();
    expect(mockedAccounts.getAgentTransactions).not.toHaveBeenCalled();
    await user.selectOptions(await screen.findByRole('combobox', { name: 'Agent' }), 'DEMOAG5');
    await waitFor(() => expect(mockedAccounts.getAgentTransactions).toHaveBeenCalledWith(5, expect.anything()));
    expect(within(screen.getByRole('combobox', { name: 'Agent' })).getAllByRole('option')[0]).toHaveTextContent('Choose an agent');
  });
});

describe('periodRange', () => {
  const now = new Date(2026, 11, 9, 15, 30);

  it('reads only its own period names from the address', () => {
    expect(asPeriodKey('90-days')).toBe('90-days');
    expect(asPeriodKey('toString')).toBe('this-week');
    expect(asPeriodKey(null)).toBe('this-week');
  });

  it('covers the legacy time frames', () => {
    expect(periodRange('this-week', now)).toEqual(weekAt(0, now));
    expect(periodRange('last-week', now)).toEqual(weekAt(-1, now));
    expect(periodRange('30-days', now)).toEqual({ start: new Date(2026, 10, 10), end: new Date(2026, 11, 10) });
    expect(periodRange('90-days', now)).toEqual({ start: new Date(2026, 8, 11), end: new Date(2026, 11, 10) });
  });
});
