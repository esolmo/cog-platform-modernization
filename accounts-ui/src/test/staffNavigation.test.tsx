import { describe, it, expect, vi, afterEach } from 'vitest';
import { render, screen } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import Layout from '../components/Layout';
import TransactionsTab from '../pages/customer-tabs/TransactionsTab';
import { useAuthStore } from '../stores/authStore';

const originalAuthState = useAuthStore.getState();

function signIn(roles: string[], userType: string, permissions: string[]) {
  useAuthStore.setState({ roles, userType, permissions, loginName: 'staff1', isAuthenticated: true });
}

function renderWithProviders(ui: React.ReactElement) {
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={queryClient}>
      <MemoryRouter>{ui}</MemoryRouter>
    </QueryClientProvider>
  );
}

afterEach(() => {
  useAuthStore.setState(originalAuthState, true);
  vi.restoreAllMocks();
});

describe('navigation for staff roles', () => {
  it('a cashier sees Customers and Batch Transactions, not the agent pages', () => {
    signIn(['Cashier'], 'Employee', ['Accounts.Read', 'Accounts.Deposit', 'Accounts.Withdraw']);
    renderWithProviders(<Layout />);

    expect(screen.getByRole('link', { name: 'Customers' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Batch Transactions' })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Agents' })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Settlement' })).not.toBeInTheDocument();
  });

  it('read-only staff see the agent pages but not Batch Transactions', () => {
    signIn(['ReadOnly'], 'Employee', ['Accounts.Read', 'Agents.Read']);
    renderWithProviders(<Layout />);

    expect(screen.getByRole('link', { name: 'Agents' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Position' })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Batch Transactions' })).not.toBeInTheDocument();
  });
});

describe('TransactionsTab for staff roles', () => {
  const history = { items: [], totalCount: 0, page: 1, pageSize: 25, totalPages: 0, hasPrevious: false, hasNext: false };

  it('offers a cashier only cash movements', () => {
    signIn(['Cashier'], 'Employee', ['Accounts.Read', 'Accounts.Deposit', 'Accounts.Withdraw']);
    renderWithProviders(<TransactionsTab customerId={1} transactions={history} />);

    const types = Array.from((screen.getByLabelText('Type') as HTMLSelectElement).options).map((o) => o.value);
    expect(types).toEqual(['Cash', 'Wire', 'Check', 'BankTransfer']);
  });

  it('offers deposit-only staff the Credit code alone', () => {
    signIn(['Teller'], 'Employee', ['Accounts.Read', 'Accounts.Deposit']);
    renderWithProviders(<TransactionsTab customerId={1} transactions={history} />);

    const codes = Array.from((screen.getByLabelText('Code') as HTMLSelectElement).options).map((o) => o.value);
    expect(codes).toEqual(['Credit']);
  });

  it('shows read-only staff the history without the posting form', () => {
    signIn(['ReadOnly'], 'Employee', ['Accounts.Read']);
    renderWithProviders(<TransactionsTab customerId={1} transactions={history} />);

    expect(screen.queryByRole('button', { name: 'Post Transaction' })).not.toBeInTheDocument();
    expect(screen.getByText('No transactions found.')).toBeInTheDocument();
  });
});
