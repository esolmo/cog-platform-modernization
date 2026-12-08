import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import { AxiosError, AxiosHeaders } from 'axios';
import * as reportsModule from '../api/reports';
import type { AgentRow, ChangedTransactionRow, CustomerRow, WagerActivityRow } from '../api/reports';
import AgentsReport from '../pages/AgentsReport';
import TransactionsReport from '../pages/TransactionsReport';
import WagersReport from '../pages/WagersReport';
import { reportErrorMessage } from '../lib/reportError';

vi.mock('../api/reports', () => ({
  reportsApi: {
    getWagerActivity: vi.fn(),
    getChangedTransactions: vi.fn(),
    searchAgents: vi.fn(),
    searchCustomers: vi.fn(),
    getPackageTracker: vi.fn(),
  },
}));
const api = vi.mocked(reportsModule.reportsApi);

// recharts measures its container; jsdom has no layout, so give it a size.
class FakeResizeObserver {
  observe(): void {}
  unobserve(): void {}
  disconnect(): void {}
}
vi.stubGlobal('ResizeObserver', FakeResizeObserver);

function renderPage(page: React.ReactElement) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={client}>
      <MemoryRouter>{page}</MemoryRouter>
    </QueryClientProvider>,
  );
}

function refused(status: number): AxiosError {
  const headers = new AxiosHeaders();
  return new AxiosError('failed', String(status), { headers }, null, {
    status, statusText: '', headers, config: { headers }, data: {},
  });
}

const SCOPE_MESSAGE = 'You may not view this report: agents see their own agents, customers and login only.';

beforeEach(() => {
  vi.resetAllMocks();
  localStorage.clear();
});

describe('reportErrorMessage', () => {
  it('explains a 403 as the caller\'s scope, and uses the fallback otherwise', () => {
    expect(reportErrorMessage(refused(403), 'F')).toBe(SCOPE_MESSAGE);
    expect(reportErrorMessage(refused(500), 'F')).toBe('F');
    expect(reportErrorMessage(new Error('x'), 'F')).toBe('F');
  });
});

// ─── Wager Activity ──────────────────────────────────────────────────────────

const wager = (documentNumber: string, tranDateTime: string, amount: number): WagerActivityRow => ({
  documentNumber, tranDateTime, tranType: 'W', amount, description: `wager ${documentNumber}`, gradeNum: 0,
});

async function runWagers(login = 'tw1'): Promise<void> {
  await userEvent.type(screen.getByLabelText('Login ID'), login);
  await userEvent.click(screen.getByRole('button', { name: 'Run Report' }));
}

describe('WagersReport', () => {
  it('runs for the login and dates entered, then lists the rows with a total', async () => {
    api.getWagerActivity.mockResolvedValue([
      wager('D-2', '2026-11-02T10:00:00', 20),
      wager('D-1', '2026-11-01T09:30:00', 12.5),
    ]);
    renderPage(<WagersReport />);
    await userEvent.clear(screen.getByLabelText('From'));
    await userEvent.type(screen.getByLabelText('From'), '2026-11-01');
    await userEvent.clear(screen.getByLabelText('To'));
    await userEvent.type(screen.getByLabelText('To'), '2026-11-30');
    await runWagers();

    expect(await screen.findByText('2 records')).toBeInTheDocument();
    expect(api.getWagerActivity).toHaveBeenCalledWith('tw1', '2026-11-01', '2026-11-30');
    expect(screen.getByText('Total: $32.50')).toBeInTheDocument();
    expect(screen.getByText('$12.50')).toBeInTheDocument();
    expect(screen.getByText('Nov 1, 2026 09:30')).toBeInTheDocument();
    expect(screen.getByText('Daily Volume')).toBeInTheDocument();
  });

  it('sorts by a column, ascending then descending', async () => {
    api.getWagerActivity.mockResolvedValue([wager('D-2', '2026-11-02T10:00:00', 20), wager('D-1', '2026-11-01T09:30:00', 5)]);
    renderPage(<WagersReport />);
    await runWagers();
    await screen.findByText('2 records');

    const documentCells = () => screen.getAllByRole('row').slice(1).map((r) => within(r).getAllByRole('cell')[0].textContent);
    await userEvent.click(screen.getByRole('columnheader', { name: /Document #/ }));
    expect(screen.getByRole('columnheader', { name: /Document # ↑/ })).toBeInTheDocument();
    expect(documentCells()).toEqual(['D-1', 'D-2']);
    await userEvent.click(screen.getByRole('columnheader', { name: /Document #/ }));
    expect(screen.getByRole('columnheader', { name: /Document # ↓/ })).toBeInTheDocument();
    expect(documentCells()).toEqual(['D-2', 'D-1']);
  });

  it('says so when the period has no activity', async () => {
    api.getWagerActivity.mockResolvedValue([]);
    renderPage(<WagersReport />);
    await runWagers();
    expect(await screen.findByText('No results found for this period.')).toBeInTheDocument();
  });

  it('shows the scope message on a 403, and no empty-result message with it', async () => {
    api.getWagerActivity.mockRejectedValue(refused(403));
    renderPage(<WagersReport />);
    await runWagers();
    expect(await screen.findByText(SCOPE_MESSAGE)).toBeInTheDocument();
    expect(screen.queryByText('No results found for this period.')).not.toBeInTheDocument();
  });

  it('shows a generic failure for other errors', async () => {
    api.getWagerActivity.mockRejectedValue(refused(500));
    renderPage(<WagersReport />);
    await runWagers();
    expect(await screen.findByText('Failed to load report.')).toBeInTheDocument();
  });

  it('shows the report is loading and blocks a second run', async () => {
    api.getWagerActivity.mockReturnValue(new Promise(() => {}));
    renderPage(<WagersReport />);
    await runWagers();
    expect(await screen.findByRole('button', { name: 'Loading...' })).toBeDisabled();
  });

  it('does not run without a login', async () => {
    renderPage(<WagersReport />);
    expect(screen.getByRole('button', { name: 'Run Report' })).toBeDisabled();
    expect(api.getWagerActivity).not.toHaveBeenCalled();
  });
});

// ─── Changed Transactions ────────────────────────────────────────────────────

const change = (loginName: string, amount: number): ChangedTransactionRow => ({
  idCustomer: 1, loginName, updatedDateTime: '2026-11-03T14:05:00', transactionType: 'C',
  amount, description: 'Adjusted', reference: `REF-${loginName}`,
});

describe('TransactionsReport', () => {
  it('passes the agent, customer, dates and agent-transactions choice', async () => {
    api.getChangedTransactions.mockResolvedValue([change('player01', 50), change('player02', -20)]);
    renderPage(<TransactionsReport />);
    await userEvent.type(screen.getByLabelText('Agent ID'), '42');
    await userEvent.clear(screen.getByLabelText('Customer ID (0 = all)'));
    await userEvent.type(screen.getByLabelText('Customer ID (0 = all)'), '7');
    await userEvent.click(screen.getByRole('checkbox', { name: 'Include agent transactions' }));
    await userEvent.click(screen.getByRole('button', { name: 'Run Report' }));

    expect(await screen.findByText('2 records')).toBeInTheDocument();
    const [agentId, customerId, , , includeAgent] = api.getChangedTransactions.mock.calls[0];
    expect({ agentId, customerId, includeAgent }).toEqual({ agentId: 42, customerId: 7, includeAgent: true });
  });

  it('shows credits in green with a plus and debits in red with a minus', async () => {
    api.getChangedTransactions.mockResolvedValue([change('player01', 50), change('player02', -20)]);
    renderPage(<TransactionsReport />);
    await userEvent.type(screen.getByLabelText('Agent ID'), '42');
    await userEvent.click(screen.getByRole('button', { name: 'Run Report' }));

    expect(await screen.findByText('+$50.00')).toHaveClass('text-green-600');
    expect(screen.getByText('-$20.00')).toHaveClass('text-red-600');
    expect(screen.getAllByText('Nov 3, 2026 14:05')).toHaveLength(2);
  });

  it('sorts by player', async () => {
    api.getChangedTransactions.mockResolvedValue([change('zed', 1), change('amy', 2)]);
    renderPage(<TransactionsReport />);
    await userEvent.type(screen.getByLabelText('Agent ID'), '42');
    await userEvent.click(screen.getByRole('button', { name: 'Run Report' }));
    await screen.findByText('2 records');

    await userEvent.click(screen.getByRole('columnheader', { name: /Player/ }));
    const players = screen.getAllByRole('row').slice(1).map((r) => within(r).getAllByRole('cell')[0].textContent);
    expect(players).toEqual(['amy', 'zed']);
    await userEvent.click(screen.getByRole('columnheader', { name: /Player/ }));
    expect(screen.getByRole('columnheader', { name: /Player ↓/ })).toBeInTheDocument();
  });

  it.each([
    [403, SCOPE_MESSAGE],
    [500, 'Failed to load transactions.'],
  ])('reports a %s without also saying there are no results', async (status, message) => {
    api.getChangedTransactions.mockRejectedValue(refused(status));
    renderPage(<TransactionsReport />);
    await userEvent.type(screen.getByLabelText('Agent ID'), '42');
    await userEvent.click(screen.getByRole('button', { name: 'Run Report' }));

    expect(await screen.findByText(message)).toBeInTheDocument();
    expect(screen.queryByText(/No .*found/)).not.toBeInTheDocument();
  });

  it('says so when nothing changed', async () => {
    api.getChangedTransactions.mockResolvedValue([]);
    renderPage(<TransactionsReport />);
    await userEvent.type(screen.getByLabelText('Agent ID'), '42');
    await userEvent.click(screen.getByRole('button', { name: 'Run Report' }));
    expect(await screen.findByText(/No .*found/)).toBeInTheDocument();
  });

  it('cannot run without an agent, and shows when it is loading', async () => {
    api.getChangedTransactions.mockReturnValue(new Promise(() => {}));
    renderPage(<TransactionsReport />);
    expect(screen.getByRole('button', { name: 'Run Report' })).toBeDisabled();
    await userEvent.type(screen.getByLabelText('Agent ID'), '42');
    await userEvent.click(screen.getByRole('button', { name: 'Run Report' }));
    expect(await screen.findByRole('button', { name: 'Loading...' })).toBeDisabled();
  });
});

// ─── Agents & Customers ──────────────────────────────────────────────────────

const agent = (id: number, isActive: boolean): AgentRow => ({
  id, loginName: `agent${id}`, fullName: `Agent ${id}`, email: `a${id}@example.com`, isActive,
});
const customer = (id: number, balance: number): CustomerRow => ({
  id, loginName: `player${id}`, fullName: `Player ${id}`, agentId: 42, balance,
});

describe('AgentsReport', () => {
  it('searches agents by id and prefix, showing whether each is active', async () => {
    api.searchAgents.mockResolvedValue([agent(43, true), agent(44, false)]);
    renderPage(<AgentsReport />);
    await userEvent.type(screen.getByLabelText('Agent ID'), '42');
    await userEvent.type(screen.getByLabelText('Search'), 'dem');
    await userEvent.click(screen.getByRole('button', { name: 'Search' }));

    expect(await screen.findByText('2 results')).toBeInTheDocument();
    expect(api.searchAgents).toHaveBeenLastCalledWith(42, 'dem');
    expect(screen.getByText('Yes')).toHaveClass('text-green-600');
    expect(screen.getByText('No')).toHaveClass('text-red-500');
    expect(api.searchCustomers).not.toHaveBeenCalled();
  });

  it('searches customers, with balances, when chosen', async () => {
    api.searchCustomers.mockResolvedValue([customer(7, 125.5)]);
    renderPage(<AgentsReport />);
    await userEvent.type(screen.getByLabelText('Agent ID'), '42');
    await userEvent.click(screen.getByRole('radio', { name: 'Customers' }));
    await userEvent.click(screen.getByRole('button', { name: 'Search' }));

    expect(await screen.findByText('1 results')).toBeInTheDocument();
    expect(screen.getByText('$125.50')).toBeInTheDocument();
    expect(api.searchAgents).not.toHaveBeenCalled();
  });

  it("after an agents search, switching to customers shows only the customers' answer", async () => {
    api.searchAgents.mockResolvedValue([agent(43, true)]);
    api.searchCustomers.mockResolvedValue([]);
    renderPage(<AgentsReport />);
    await userEvent.type(screen.getByLabelText('Agent ID'), '42');
    await userEvent.click(screen.getByRole('button', { name: 'Search' }));
    await screen.findByText('1 results');

    await userEvent.click(screen.getByRole('radio', { name: 'Customers' }));

    expect(await screen.findByText('No results found.')).toBeInTheDocument();
    expect(screen.queryByText(/results$/)).not.toBeInTheDocument();
    expect(screen.queryByRole('table')).not.toBeInTheDocument();
  });

  it('shows the scope message on a 403, and a generic failure otherwise', async () => {
    api.searchAgents.mockRejectedValue(refused(403));
    api.searchCustomers.mockRejectedValue(refused(500));
    renderPage(<AgentsReport />);
    await userEvent.type(screen.getByLabelText('Agent ID'), '42');
    await userEvent.click(screen.getByRole('button', { name: 'Search' }));
    expect(await screen.findByText(SCOPE_MESSAGE)).toBeInTheDocument();
    expect(screen.queryByText('No results found.')).not.toBeInTheDocument();

    await userEvent.click(screen.getByRole('radio', { name: 'Customers' }));
    expect(await screen.findByText('Failed to search.')).toBeInTheDocument();
  });

  it('cannot search without an agent, and shows when it is searching', async () => {
    api.searchAgents.mockReturnValue(new Promise(() => {}));
    renderPage(<AgentsReport />);
    expect(screen.getByRole('button', { name: 'Search' })).toBeDisabled();
    await userEvent.type(screen.getByLabelText('Agent ID'), '42');
    await userEvent.click(screen.getByRole('button', { name: 'Search' }));
    await waitFor(() => expect(screen.getByRole('button', { name: 'Searching...' })).toBeDisabled());
  });
});

describe('query limits', () => {
  it('stops the login at the 20 characters the service accepts', async () => {
    api.getWagerActivity.mockResolvedValue([]);
    renderPage(<WagersReport />);
    const login = screen.getByLabelText('Login ID');
    await userEvent.type(login, 'a-login-of-twenty-chars-and-more');

    expect(login).toHaveValue('a-login-of-twenty-ch');
    await userEvent.click(screen.getByRole('button', { name: 'Run Report' }));
    await waitFor(() => expect(api.getWagerActivity).toHaveBeenCalled());
    expect(api.getWagerActivity.mock.calls[0][0]).toBe('a-login-of-twenty-ch');
  });

  it('stops the search at the 10 characters the service accepts', async () => {
    api.searchAgents.mockResolvedValue([]);
    renderPage(<AgentsReport />);
    await userEvent.type(screen.getByLabelText('Agent ID'), '42');
    await userEvent.type(screen.getByLabelText('Search'), 'zzz-no-such-agent');
    await userEvent.click(screen.getByRole('button', { name: 'Search' }));

    await waitFor(() => expect(api.searchAgents).toHaveBeenLastCalledWith(42, 'zzz-no-suc'));
  });
});
