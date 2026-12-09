import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import App from '../App';
import LoginPage from '../pages/LoginPage';
import RequireAuth from '../components/RequireAuth';
import Layout from '../components/Layout';
import apiClient from '../api/client';
import { useAuthStore } from '../stores/authStore';
import { httpError, renderAt, signIn } from './helpers';

vi.mock('../api/client', () => ({ default: { post: vi.fn() } }));

// The routes are under test here, not the pages: each page is a stub that names itself.
vi.mock('../pages/CustomerListPage', () => ({ default: () => <p>page:customers</p> }));
vi.mock('../pages/CreateCustomerPage', () => ({ default: () => <p>page:customer-new</p> }));
vi.mock('../pages/CustomerDashboardPage', () => ({ default: () => <p>page:customer</p> }));
vi.mock('../pages/AgentListPage', () => ({ default: () => <p>page:agents</p> }));
vi.mock('../pages/AgentDetailPage', () => ({ default: () => <p>page:agent</p> }));
vi.mock('../pages/AgentHierarchyPage', () => ({ default: () => <p>page:hierarchy</p> }));
vi.mock('../pages/SettlementPage', () => ({ default: () => <p>page:settlement</p> }));
vi.mock('../pages/PositionPage', () => ({ default: () => <p>page:position</p> }));
vi.mock('../pages/BatchTransactionsPage', () => ({ default: () => <p>page:batch</p> }));
vi.mock('@tanstack/react-query-devtools', () => ({ ReactQueryDevtools: () => null }));

const post = vi.mocked(apiClient.post);

const LOGIN = {
  accessToken: 'a', refreshToken: 'r', domainEntityId: 3, loginName: 'agent03',
  roles: ['Agent'], userType: 'Agent', permissions: ['Accounts.Read'],
};

beforeEach(() => {
  vi.resetAllMocks();
  useAuthStore.getState().clearAuth();
});

describe('LoginPage', () => {
  async function submit(at = '/login'): Promise<void> {
    renderAt(<LoginPage />, { path: '/login', at });
    await userEvent.type(screen.getByLabelText('Username'), 'agent03');
    await userEvent.type(screen.getByLabelText('Password'), 'secret');
    await userEvent.click(screen.getByRole('button', { name: 'Sign in' }));
  }

  it('signs an agent in with its agent id and goes to the customers', async () => {
    post.mockResolvedValue({ data: LOGIN });
    await submit();

    await waitFor(() => expect(screen.getByTestId('location')).toHaveTextContent('/customers'));
    expect(post).toHaveBeenCalledWith('/auth/login', { loginName: 'agent03', password: 'secret' });
    expect(useAuthStore.getState()).toMatchObject({
      isAuthenticated: true, agentId: 3, loginName: 'agent03', userType: 'Agent', permissions: ['Accounts.Read'],
    });
  });

  it('gives staff no agent id and no permissions it was not sent', async () => {
    post.mockResolvedValue({ data: { ...LOGIN, userType: 'Employee', domainEntityId: 77, permissions: undefined } });
    await submit();

    await waitFor(() => expect(useAuthStore.getState().isAuthenticated).toBe(true));
    expect(useAuthStore.getState()).toMatchObject({ agentId: null, permissions: [] });
  });

  it('returns to the page that sent the user to sign in', async () => {
    post.mockResolvedValue({ data: LOGIN });
    render(
      <MemoryRouter initialEntries={['/agents/7']}>
        <Routes>
          <Route path="/agents/:id" element={<RequireAuth><p>agent page</p></RequireAuth>} />
          <Route path="/login" element={<LoginPage />} />
        </Routes>
      </MemoryRouter>,
    );

    await userEvent.type(await screen.findByLabelText('Username'), 'agent03');
    await userEvent.type(screen.getByLabelText('Password'), 'secret');
    await userEvent.click(screen.getByRole('button', { name: 'Sign in' }));

    expect(await screen.findByText('agent page')).toBeInTheDocument();
  });

  it('requires both fields', async () => {
    renderAt(<LoginPage />, { path: '/login', at: '/login' });
    await userEvent.click(screen.getByRole('button', { name: 'Sign in' }));

    expect(await screen.findByText('Login name is required')).toBeInTheDocument();
    expect(screen.getByText('Password is required')).toBeInTheDocument();
    expect(post).not.toHaveBeenCalled();
  });

  it('says the credentials were wrong on a 401', async () => {
    post.mockRejectedValue(httpError(401));
    await submit();

    expect(await screen.findByRole('alert')).toHaveTextContent('Invalid credentials. Please try again.');
  });

  it.each([
    ['a server error', httpError(500)],
    ['a network failure', new Error('Network Error')],
  ])('does not blame the credentials for %s', async (_case, error) => {
    post.mockRejectedValue(error);
    await submit();

    expect(await screen.findByRole('alert')).toHaveTextContent('Could not sign in right now. Please try again.');
  });
});

describe('Layout', () => {
  function renderLayout(): void {
    render(
      <MemoryRouter initialEntries={['/customers']}>
        <Routes>
          <Route element={<Layout />}>
            <Route path="/customers" element={<p>customers page</p>} />
          </Route>
          <Route path="/login" element={<p>login page</p>} />
        </Routes>
      </MemoryRouter>,
    );
  }

  it('shows who is signed in, the agent pages and batch entry to an agent', () => {
    signIn({ roles: ['Agent'], loginName: 'agent03' });
    renderLayout();

    expect(screen.getByText('agent03')).toBeInTheDocument();
    expect(screen.getAllByRole('link').map((l) => l.textContent)).toEqual(
      ['Customers', 'Agents', 'Settlement', 'Position', 'Weekly Figures', 'Position by Game', 'Customer Transactions', 'IP Checker', 'Batch Transactions'],
    );
  });

  it('shows only customers to a read-only staff login', () => {
    signIn({ roles: ['ReadOnly'], userType: 'Employee', permissions: ['Accounts.Read'], agentId: null });
    renderLayout();

    expect(screen.getAllByRole('link').map((l) => l.textContent)).toEqual(['Customers']);
  });

  it('signs out and goes to the login page', async () => {
    signIn({ roles: ['Agent'] });
    renderLayout();

    await userEvent.click(screen.getByRole('button', { name: 'Sign out' }));

    expect(await screen.findByText('login page')).toBeInTheDocument();
    expect(useAuthStore.getState().isAuthenticated).toBe(false);
  });
});

describe('App routes', () => {
  function renderApp(path: string): void {
    window.history.pushState({}, '', path);
    render(<App />);
  }

  it('sends a signed-out user to the login page', async () => {
    renderApp('/agents');

    expect(await screen.findByRole('heading', { name: 'COG Accounts' })).toBeInTheDocument();
    expect(window.location.pathname).toBe('/login');
  });

  it('opens the customers at the root', async () => {
    signIn({ roles: ['Agent'] });
    renderApp('/');

    expect(await screen.findByText('page:customers')).toBeInTheDocument();
    expect(window.location.pathname).toBe('/customers');
  });

  it('sends an unknown path to the customers', async () => {
    signIn({ roles: ['Agent'] });
    renderApp('/no/such/page');

    expect(await screen.findByText('page:customers')).toBeInTheDocument();
  });

  it.each([
    ['/customers/new', 'page:customer-new'],
    ['/customers/5', 'page:customer'],
    ['/agents', 'page:agents'],
    ['/agents/3', 'page:agent'],
    ['/agents/3/hierarchy', 'page:hierarchy'],
    ['/settlement', 'page:settlement'],
    ['/position', 'page:position'],
    ['/transactions/batch', 'page:batch'],
  ])('routes %s inside the layout', async (path, page) => {
    signIn({ roles: ['Admin'], userType: 'Employee', agentId: null });
    renderApp(path);

    expect(await screen.findByText(page)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Sign out' })).toBeInTheDocument();
  });
});
