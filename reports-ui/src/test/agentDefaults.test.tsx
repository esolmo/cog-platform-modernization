import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import AgentsReport from '../pages/AgentsReport';
import TransactionsReport from '../pages/TransactionsReport';
import WagersReport from '../pages/WagersReport';
import { saveToken } from '../lib/session';
import { AGENT_CLAIMS, SUPERVISOR_CLAIMS, fakeToken } from './token';

vi.mock('../api/reports', () => ({
  reportsApi: {
    getWagerActivity: vi.fn().mockResolvedValue([]),
    getChangedTransactions: vi.fn().mockResolvedValue([]),
    searchAgents: vi.fn().mockResolvedValue([]),
    searchCustomers: vi.fn().mockResolvedValue([]),
    getPackageTracker: vi.fn().mockResolvedValue([]),
  },
}));

function renderPage(page: React.ReactElement) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(
    <QueryClientProvider client={client}>
      <MemoryRouter>{page}</MemoryRouter>
    </QueryClientProvider>,
  );
}

describe('report forms', () => {
  beforeEach(() => localStorage.clear());

  it('start an agent from its own agent id and login', () => {
    saveToken(fakeToken(AGENT_CLAIMS));

    renderPage(<AgentsReport />);
    expect(screen.getByLabelText('Agent ID')).toHaveValue(42);
  });

  it('start an agent\'s wager activity from its own login', () => {
    saveToken(fakeToken(AGENT_CLAIMS));

    renderPage(<WagersReport />);
    expect(screen.getByRole('textbox', { name: /login/i })).toHaveValue('demomaster');
  });

  it('leave staff to choose the agent', () => {
    saveToken(fakeToken(SUPERVISOR_CLAIMS));

    renderPage(<TransactionsReport />);
    expect(screen.getAllByRole('spinbutton')[0]).toHaveValue(null);
  });
});
