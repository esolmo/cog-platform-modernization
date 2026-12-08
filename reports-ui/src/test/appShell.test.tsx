import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import App from '../App';
import { readSession, saveToken } from '../lib/session';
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

function renderApp(path: string) {
  window.history.pushState({}, '', path);
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={client}><App /></QueryClientProvider>);
}

beforeEach(() => localStorage.clear());

describe('App routes', () => {
  it('sends a visitor without a token to the sign-in page', () => {
    renderApp('/transactions');
    expect(screen.getByRole('heading', { name: 'COG Reports' })).toBeInTheDocument();
    expect(screen.getByLabelText('Username')).toBeInTheDocument();
  });

  it('treats an expired token as signed out', () => {
    saveToken(fakeToken(SUPERVISOR_CLAIMS, -60));
    renderApp('/wagers');
    expect(screen.getByLabelText('Username')).toBeInTheDocument();
  });

  it('opens wager activity from / and from an unknown path', async () => {
    saveToken(fakeToken(SUPERVISOR_CLAIMS));
    const first = renderApp('/');
    expect(await screen.findByRole('heading', { name: 'Wager Activity' })).toBeInTheDocument();
    expect(window.location.pathname).toBe('/wagers');
    first.unmount();

    renderApp('/no-such-report');
    await waitFor(() => expect(window.location.pathname).toBe('/wagers'));
  });

  it.each([
    ['/transactions', 'Changed Transactions'],
    ['/agents', 'Agents & Customers'],
  ])('opens %s', (path, heading) => {
    saveToken(fakeToken(SUPERVISOR_CLAIMS));
    renderApp(path);
    expect(screen.getByRole('heading', { level: 2, name: heading })).toBeInTheDocument();
  });
});

describe('DashboardLayout', () => {
  it("shows an agent's login and agent id", () => {
    saveToken(fakeToken(AGENT_CLAIMS));
    renderApp('/agents');
    expect(screen.getByTestId('signed-in-as')).toHaveTextContent('demomaster · agent #42');
  });

  it('shows only the login for staff', () => {
    saveToken(fakeToken(SUPERVISOR_CLAIMS));
    renderApp('/agents');
    expect(screen.getByTestId('signed-in-as')).toHaveTextContent(/^supervisor1$/);
  });

  it('highlights the current report and moves between them', async () => {
    saveToken(fakeToken(SUPERVISOR_CLAIMS));
    renderApp('/wagers');
    expect(screen.getByRole('link', { name: 'Wager Activity' })).toHaveClass('bg-indigo-600');

    await userEvent.click(screen.getByRole('link', { name: 'Changed Transactions' }));
    expect(screen.getByRole('link', { name: 'Changed Transactions' })).toHaveClass('bg-indigo-600');
    expect(screen.getByRole('link', { name: 'Wager Activity' })).not.toHaveClass('bg-indigo-600');
  });

  it('signs out: drops the token and returns to the sign-in page', async () => {
    saveToken(fakeToken(SUPERVISOR_CLAIMS));
    renderApp('/wagers');
    await userEvent.click(screen.getByRole('button', { name: 'Sign out' }));

    expect(await screen.findByLabelText('Username')).toBeInTheDocument();
    expect(readSession()).toBeNull();
  });
});
