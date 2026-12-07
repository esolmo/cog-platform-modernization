import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { render, screen, waitFor, within, fireEvent } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import axios from 'axios';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { usersApi } from '../api/users';
import { rolesApi } from '../api/roles';
import { configApi, type AuditLogDto, type SystemConfigDto } from '../api/config';
import LoginPage from '../pages/LoginPage';
import UsersPage from '../pages/UsersPage';
import RolesPage from '../pages/RolesPage';
import SystemConfigPage from '../pages/SystemConfigPage';
import AuditLogPage from '../pages/AuditLogPage';
import DashboardLayout from '../layouts/DashboardLayout';
import App from '../App';
import { useAuthStore } from '../store/authStore';
import { httpError, makeRole, makeUser, renderAt, signIn, usersPage } from './helpers';

vi.mock('axios', async (importOriginal) => {
  const actual = await importOriginal<typeof import('axios')>();
  return { ...actual, default: { ...actual.default, post: vi.fn(), create: actual.default.create } };
});
vi.mock('../api/users', () => ({ usersApi: { list: vi.fn(), get: vi.fn(), create: vi.fn(), update: vi.fn(), resetPassword: vi.fn(), delete: vi.fn() } }));
vi.mock('../api/roles', () => ({ rolesApi: { list: vi.fn(), get: vi.fn(), permissions: vi.fn(), create: vi.fn(), update: vi.fn(), delete: vi.fn() } }));
vi.mock('../api/config', () => ({ configApi: { list: vi.fn(), upsert: vi.fn(), delete: vi.fn(), auditLogs: vi.fn() } }));

const users = vi.mocked(usersApi);
const roles = vi.mocked(rolesApi);
const config = vi.mocked(configApi);
const post = vi.mocked(axios.post);

beforeEach(() => {
  vi.resetAllMocks();
  useAuthStore.getState().clearAuth();
  signIn();
});

afterEach(() => {
  vi.restoreAllMocks();
});

describe('LoginPage', () => {
  const LOGIN = {
    accessToken: 'a', refreshToken: 'r', userId: 9, loginName: 'root', userType: 'Employee',
    domainEntityId: null, roles: ['Admin'], permissions: ['Admin.Users'],
  };

  async function submit(): Promise<void> {
    renderAt(<LoginPage />, { path: '/login', at: '/login' });
    await userEvent.type(screen.getByLabelText('Username'), 'root');
    await userEvent.type(screen.getByLabelText('Password'), 'secret');
    await userEvent.click(screen.getByRole('button', { name: 'Sign in' }));
  }

  beforeEach(() => useAuthStore.getState().clearAuth());

  it('signs in, keeps the user, and goes to the dashboard', async () => {
    post.mockResolvedValue({ data: LOGIN });
    await submit();

    await waitFor(() => expect(screen.getByTestId('location')).toHaveTextContent(/^\/$/));
    expect(post).toHaveBeenCalledWith('/api/auth/login', { loginName: 'root', password: 'secret' });
    expect(useAuthStore.getState()).toMatchObject({ isAuthenticated: true, user: { id: 9, loginName: 'root', permissions: ['Admin.Users'] } });
    expect(useAuthStore.getState().hasPermission('Admin.Users')).toBe(true);
  });

  it('treats missing roles and permissions as none, instead of failing later', async () => {
    post.mockResolvedValue({ data: { ...LOGIN, roles: undefined, permissions: undefined } });
    await submit();

    await waitFor(() => expect(useAuthStore.getState().isAuthenticated).toBe(true));
    expect(useAuthStore.getState().user).toMatchObject({ roles: [], permissions: [] });
    expect(useAuthStore.getState().hasPermission('Admin.Users')).toBe(false);
  });

  it('requires both fields', async () => {
    renderAt(<LoginPage />, { path: '/login', at: '/login' });
    await userEvent.click(screen.getByRole('button', { name: 'Sign in' }));

    expect(await screen.findByText('Username is required')).toBeInTheDocument();
    expect(screen.getByText('Password is required')).toBeInTheDocument();
    expect(post).not.toHaveBeenCalled();
  });

  it('says the credentials were wrong on a 401', async () => {
    post.mockRejectedValue(httpError(401));
    await submit();
    expect(await screen.findByRole('alert')).toHaveTextContent('Invalid username or password.');
  });

  it.each([
    ['a server error', httpError(503)],
    ['a network failure', new Error('Network Error')],
  ])('does not blame the credentials for %s', async (_case, error) => {
    post.mockRejectedValue(error);
    await submit();
    expect(await screen.findByRole('alert')).toHaveTextContent('Could not sign in right now. Please try again.');
  });
});

// main.tsx gives the app its query client.
function renderApp(path: string): void {
  window.history.pushState({}, '', path);
  render(<QueryClientProvider client={new QueryClient()}><App /></QueryClientProvider>);
}

describe('DashboardLayout and routes', () => {
  it('shows who is signed in and the sections, and signs out', async () => {
    render(
      <MemoryRouter initialEntries={['/users']}>
        <Routes>
          <Route element={<DashboardLayout />}>
            <Route path="/users" element={<p>users page</p>} />
          </Route>
          <Route path="/login" element={<p>login page</p>} />
        </Routes>
      </MemoryRouter>,
    );

    expect(screen.getByText('admin')).toBeInTheDocument();
    expect(screen.getAllByRole('link').map((l) => l.textContent)).toEqual(['Users', 'Roles & Permissions', 'System Config', 'Audit Log']);
    expect(screen.getByRole('link', { name: 'Users' })).toHaveClass('bg-indigo-600');

    await userEvent.click(screen.getByRole('button', { name: 'Sign out' }));
    expect(await screen.findByText('login page')).toBeInTheDocument();
    expect(useAuthStore.getState().isAuthenticated).toBe(false);
  });

  it('shows no name when the user is unknown', () => {
    useAuthStore.setState({ user: null });
    render(<MemoryRouter><Routes><Route path="*" element={<DashboardLayout />} /></Routes></MemoryRouter>);
    expect(screen.getByRole('heading', { name: 'COG Admin' }).nextElementSibling).toBeNull();
  });

  it('sends a signed-out user to the login page', async () => {
    useAuthStore.getState().clearAuth();
    renderApp('/roles');

    expect(await screen.findByRole('button', { name: 'Sign in' })).toBeInTheDocument();
    expect(window.location.pathname).toBe('/login');
  });

  it.each([
    ['/', 'Users'],
    ['/roles', 'Roles & Permissions'],
    ['/config', 'System Configuration'],
    ['/audit', 'Audit Log'],
  ])('opens %s for a signed-in admin', async (path, heading) => {
    users.list.mockReturnValue(new Promise(() => {}));
    roles.list.mockReturnValue(new Promise(() => {}));
    roles.permissions.mockReturnValue(new Promise(() => {}));
    config.list.mockReturnValue(new Promise(() => {}));
    config.auditLogs.mockReturnValue(new Promise(() => {}));
    renderApp(path);

    expect(await screen.findByRole('heading', { level: 2, name: heading })).toBeInTheDocument();
  });
});

describe('UsersPage', () => {
  const CASHIER = makeRole();
  const AUDITOR = makeRole({ id: 2, name: 'Auditor', description: '' });
  const RETIRED = makeRole({ id: 3, name: 'Retired', isActive: false });

  beforeEach(() => {
    roles.list.mockResolvedValue([CASHIER, AUDITOR, RETIRED]);
  });

  it('lists users with their roles and status', async () => {
    users.list.mockResolvedValue(usersPage([makeUser(), makeUser({ id: 2, username: 'bob', isActive: false, roles: [] })]));
    renderAt(<UsersPage />);

    expect(screen.getByText('Loading...')).toBeInTheDocument();
    const bob = (await screen.findByText('bob')).closest('tr')!;
    expect(within(bob).getByText('Inactive')).toHaveClass('bg-red-100');
    expect(within(bob).queryByRole('button', { name: 'Deactivate bob' })).not.toBeInTheDocument();
    expect(screen.getByText('Cashier', { selector: 'span' })).toBeInTheDocument();
    expect(users.list).toHaveBeenCalledWith(1, 20, undefined);
  });

  it('searches from the first page, and pages through the results', async () => {
    users.list.mockImplementation(async (page = 1, _size, search) =>
      usersPage([makeUser({ id: page, username: `${search ?? 'all'}-${page}` })], { page, totalPages: 2, totalCount: 2, hasPrevious: page > 1, hasNext: page < 2 }));
    renderAt(<UsersPage />);

    expect(await screen.findByText('Page 1 of 2')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Next' }));
    expect(await screen.findByText('all-2')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Previous' }));
    expect(await screen.findByText('all-1')).toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: 'Next' }));
    await screen.findByText('all-2');
    await userEvent.type(screen.getByLabelText('Search users'), 'al');
    expect(await screen.findByText('al-1')).toBeInTheDocument();
    expect(users.list).toHaveBeenLastCalledWith(1, 20, 'al');
  });

  it('says when no users match, and when they could not be loaded', async () => {
    users.list.mockResolvedValueOnce(usersPage([]));
    const { unmount } = renderAt(<UsersPage />);
    expect(await screen.findByText('No users found.')).toBeInTheDocument();
    unmount();

    users.list.mockRejectedValueOnce(httpError(500));
    renderAt(<UsersPage />);
    expect(await screen.findByRole('alert')).toHaveTextContent('Could not load the users.');
  });

  it('creates a user with the roles picked', async () => {
    users.list.mockResolvedValue(usersPage([]));
    users.create.mockResolvedValue(makeUser());
    renderAt(<UsersPage />);

    await userEvent.click(await screen.findByRole('button', { name: '+ New User' }));
    expect(screen.queryByText('Retired')).not.toBeInTheDocument();
    await userEvent.type(screen.getByLabelText('Username'), 'carol');
    await userEvent.type(screen.getByLabelText('Password'), 'longenough');
    await userEvent.type(screen.getByLabelText('First name'), 'Carol');
    await userEvent.type(screen.getByLabelText('Last name'), 'Jones');
    await userEvent.type(screen.getByLabelText('Email'), 'carol@cog.test');
    await userEvent.selectOptions(screen.getByLabelText('Access level'), 'Manager');
    await userEvent.click(screen.getByRole('checkbox', { name: /Auditor/ }));
    await userEvent.click(screen.getByRole('checkbox', { name: /Cashier/ }));
    await userEvent.click(screen.getByRole('checkbox', { name: /Cashier/ }));
    await userEvent.click(screen.getByRole('button', { name: 'Create user' }));

    await waitFor(() => expect(screen.queryByRole('heading', { name: 'New User' })).not.toBeInTheDocument());
    expect(users.create.mock.calls[0][0]).toEqual({
      username: 'carol', password: 'longenough', email: 'carol@cog.test', firstName: 'Carol', lastName: 'Jones',
      maxAccessLevel: 'Manager', roleIds: [2],
    });
  });

  it('shows every validation message, including the names', async () => {
    users.list.mockResolvedValue(usersPage([]));
    renderAt(<UsersPage />);

    await userEvent.click(await screen.findByRole('button', { name: '+ New User' }));
    await userEvent.click(screen.getByRole('button', { name: 'Create user' }));

    expect(await screen.findByText('Min 2 characters')).toBeInTheDocument();
    expect(screen.getByText('Min 8 characters')).toBeInTheDocument();
    expect(screen.getByText('Valid email required')).toBeInTheDocument();
    expect(screen.getAllByText('Required')).toHaveLength(2);
    expect(users.create).not.toHaveBeenCalled();
  });

  it('shows why a user was refused, and starts clean when opened again', async () => {
    users.list.mockResolvedValue(usersPage([]));
    users.create.mockRejectedValue(httpError(409, { error: "Login 'carol' is already taken.", code: 'DUPLICATE_LOGIN' }));
    renderAt(<UsersPage />);

    await userEvent.click(await screen.findByRole('button', { name: '+ New User' }));
    await userEvent.type(screen.getByLabelText('Username'), 'carol');
    await userEvent.type(screen.getByLabelText('Password'), 'longenough');
    await userEvent.type(screen.getByLabelText('First name'), 'C');
    await userEvent.type(screen.getByLabelText('Last name'), 'J');
    await userEvent.type(screen.getByLabelText('Email'), 'c@cog.test');
    await userEvent.click(screen.getByRole('button', { name: 'Create user' }));
    expect(await screen.findByRole('alert')).toHaveTextContent("Login 'carol' is already taken.");

    await userEvent.click(screen.getByRole('button', { name: 'Cancel' }));
    await userEvent.click(screen.getByRole('button', { name: '+ New User' }));
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    expect(screen.getByLabelText('Username')).toHaveValue('');
  });

  it('says when there are no roles to give, or they could not be loaded', async () => {
    users.list.mockResolvedValue(usersPage([]));
    roles.list.mockResolvedValueOnce([]);
    const { unmount } = renderAt(<UsersPage />);
    await userEvent.click(await screen.findByRole('button', { name: '+ New User' }));
    expect(await screen.findByText('No roles available — create roles first.')).toBeInTheDocument();
    unmount();

    roles.list.mockRejectedValueOnce(httpError(500));
    renderAt(<UsersPage />);
    await userEvent.click(await screen.findByRole('button', { name: '+ New User' }));
    expect(await screen.findByText('Could not load the roles.')).toBeInTheDocument();
  });

  it('edits a user, starting from the roles they hold', async () => {
    users.list.mockResolvedValue(usersPage([makeUser({ roles: ['Cashier', 'Retired'] })]));
    users.update.mockResolvedValue(makeUser());
    renderAt(<UsersPage />);

    await userEvent.click(await screen.findByRole('button', { name: 'Edit alice' }));
    await waitFor(() => expect(screen.getByRole('checkbox', { name: /Cashier/ })).toBeChecked());
    expect(screen.getByLabelText('First name')).toHaveValue('Alice');
    await userEvent.click(screen.getByRole('checkbox', { name: /Auditor/ }));
    await userEvent.click(screen.getByLabelText('Active'));
    await userEvent.click(screen.getByRole('button', { name: 'Save changes' }));

    await waitFor(() => expect(users.update).toHaveBeenCalledWith(1, {
      email: 'alice@cog.test', firstName: 'Alice', lastName: 'Smith', maxAccessLevel: 'Standard', isActive: false,
      // The inactive role the user holds is kept, though it is not offered.
      roleIds: [1, 3, 2],
    }));
    await waitFor(() => expect(screen.queryByRole('heading', { name: 'Edit User' })).not.toBeInTheDocument());
  });

  it('will not save an edit before the roles are known, since that would remove them all', async () => {
    users.list.mockResolvedValue(usersPage([makeUser()]));
    roles.list.mockReturnValue(new Promise(() => {}));
    renderAt(<UsersPage />);

    await userEvent.click(await screen.findByRole('button', { name: 'Edit alice' }));
    expect(screen.getByText('Loading roles...')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Save changes' })).toBeDisabled();
  });

  it('validates an edit, shows a refusal, and cancels', async () => {
    users.list.mockResolvedValue(usersPage([makeUser()]));
    roles.list.mockResolvedValue([]);
    users.update.mockRejectedValue(httpError(409, { error: 'Cannot deactivate the last admin.', code: 'LAST_ADMIN' }));
    renderAt(<UsersPage />);

    await userEvent.click(await screen.findByRole('button', { name: 'Edit alice' }));
    expect(await screen.findByText('No roles available.')).toBeInTheDocument();
    await userEvent.clear(screen.getByLabelText('First name'));
    await userEvent.clear(screen.getByLabelText('Last name'));
    await userEvent.clear(screen.getByLabelText('Email'));
    await userEvent.click(screen.getByRole('button', { name: 'Save changes' }));
    expect(await screen.findByText('Valid email required')).toBeInTheDocument();
    expect(screen.getAllByText('Required')).toHaveLength(2);

    await userEvent.type(screen.getByLabelText('First name'), 'A');
    await userEvent.type(screen.getByLabelText('Last name'), 'S');
    await userEvent.type(screen.getByLabelText('Email'), 'a@cog.test');
    await userEvent.click(screen.getByRole('button', { name: 'Save changes' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Cannot deactivate the last admin.');

    await userEvent.click(screen.getByRole('button', { name: 'Cancel' }));
    expect(screen.queryByRole('heading', { name: 'Edit User' })).not.toBeInTheDocument();
  });

  it('deactivates only after confirmation, and shows a refusal', async () => {
    users.list.mockResolvedValue(usersPage([makeUser()]));
    users.delete.mockRejectedValue(httpError(403));
    const confirm = vi.spyOn(window, 'confirm').mockReturnValueOnce(false).mockReturnValueOnce(true);
    renderAt(<UsersPage />);

    await userEvent.click(await screen.findByRole('button', { name: 'Deactivate alice' }));
    expect(confirm).toHaveBeenCalledWith('Deactivate alice?');
    expect(users.delete).not.toHaveBeenCalled();

    await userEvent.click(screen.getByRole('button', { name: 'Deactivate alice' }));
    await waitFor(() => expect(users.delete.mock.calls[0][0]).toBe(1));
    expect(await screen.findByRole('alert')).toHaveTextContent('You are not allowed to make this change.');
  });
});

describe('RolesPage', () => {
  const PERMS = [
    { id: 1, name: 'Users.Read', category: 'Users', description: 'See users' },
    { id: 2, name: 'Users.Write', category: 'Users', description: 'Change users' },
    { id: 3, name: 'Config.Write', category: 'Config', description: 'Change settings' },
  ];

  it('lists roles and expands one to show its permissions', async () => {
    roles.list.mockResolvedValue([
      makeRole({ permissions: [PERMS[0]], userCount: 1 }),
      makeRole({ id: 2, name: 'Admin', isSystemRole: true, isActive: false, permissions: [], userCount: 3 }),
    ]);
    roles.permissions.mockResolvedValue(PERMS);
    renderAt(<RolesPage />);

    const cashier = await screen.findByRole('button', { name: /^Cashier/ });
    expect(cashier).toHaveTextContent('1 user · 1 permission');
    expect(screen.getByRole('button', { name: /^Admin/ })).toHaveTextContent('3 users · 0 permissions');
    expect(screen.getByText('System')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Delete Admin' })).not.toBeInTheDocument();

    await userEvent.click(cashier);
    expect(cashier).toHaveAttribute('aria-expanded', 'true');
    expect(screen.getByText('Takes deposits')).toBeInTheDocument();
    expect(screen.getByText('Users.Read')).toHaveAttribute('title', 'See users');
    await userEvent.click(screen.getByRole('button', { name: /^Admin/ }));
    expect(screen.getByText('No permissions.')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: /^Admin/ }));
    expect(screen.queryByText('No permissions.')).not.toBeInTheDocument();
  });

  it('says when there are no roles, and when they could not be loaded', async () => {
    roles.permissions.mockResolvedValue([]);
    roles.list.mockResolvedValueOnce([]);
    const { unmount } = renderAt(<RolesPage />);
    expect(await screen.findByText('No roles yet.')).toBeInTheDocument();
    unmount();

    roles.list.mockRejectedValueOnce(httpError(500));
    renderAt(<RolesPage />);
    expect(await screen.findByRole('alert')).toHaveTextContent('Could not load the roles.');
  });

  it('creates a role with permissions grouped by category', async () => {
    roles.list.mockResolvedValue([]);
    roles.permissions.mockResolvedValue(PERMS);
    roles.create.mockResolvedValue(makeRole());
    renderAt(<RolesPage />);

    await userEvent.click(await screen.findByRole('button', { name: '+ New Role' }));
    expect(screen.getByText('Users', { selector: 'p' })).toBeInTheDocument();
    expect(screen.getByText('Config', { selector: 'p' })).toBeInTheDocument();
    await userEvent.type(screen.getByLabelText('Role name'), 'Ops');
    await userEvent.type(screen.getByLabelText('Description'), 'Operations');
    await userEvent.click(screen.getByRole('checkbox', { name: 'Users.Write' }));
    await userEvent.click(screen.getByRole('checkbox', { name: 'Config.Write' }));
    await userEvent.click(screen.getByRole('checkbox', { name: 'Users.Write' }));
    await userEvent.click(screen.getByRole('button', { name: 'Create role' }));

    await waitFor(() => expect(roles.create.mock.calls[0][0]).toEqual({ name: 'Ops', description: 'Operations', permissionIds: [3] }));
    await waitFor(() => expect(screen.queryByRole('heading', { name: 'New Role' })).not.toBeInTheDocument());
  });

  it('shows the name and description messages, then why a role was refused', async () => {
    roles.list.mockResolvedValue([]);
    roles.permissions.mockResolvedValue([]);
    roles.create.mockRejectedValue(httpError(409, { error: 'A role with that name already exists.', code: 'DUPLICATE_ROLE' }));
    renderAt(<RolesPage />);

    await userEvent.click(await screen.findByRole('button', { name: '+ New Role' }));
    await userEvent.click(screen.getByRole('button', { name: 'Create role' }));
    expect(await screen.findByText('Min 2 characters')).toBeInTheDocument();
    expect(screen.getByText('Required')).toBeInTheDocument();

    await userEvent.type(screen.getByLabelText('Role name'), 'Ops');
    await userEvent.type(screen.getByLabelText('Description'), 'x');
    await userEvent.click(screen.getByRole('button', { name: 'Create role' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('A role with that name already exists.');

    await userEvent.click(screen.getByRole('button', { name: 'Cancel' }));
    await userEvent.click(screen.getByRole('button', { name: '+ New Role' }));
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  });

  it('says when the permissions could not be loaded', async () => {
    roles.list.mockResolvedValue([]);
    roles.permissions.mockRejectedValue(httpError(500));
    renderAt(<RolesPage />);

    await userEvent.click(await screen.findByRole('button', { name: '+ New Role' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Could not load the permissions.');
  });

  it('deletes only after confirmation, and shows a refusal', async () => {
    roles.list.mockResolvedValue([makeRole()]);
    roles.permissions.mockResolvedValue([]);
    roles.delete.mockRejectedValue(httpError(409, { error: 'The role is assigned to users.', code: 'ROLE_IN_USE' }));
    vi.spyOn(window, 'confirm').mockReturnValueOnce(false).mockReturnValueOnce(true);
    renderAt(<RolesPage />);

    await userEvent.click(await screen.findByRole('button', { name: 'Delete Cashier' }));
    expect(roles.delete).not.toHaveBeenCalled();
    await userEvent.click(screen.getByRole('button', { name: 'Delete Cashier' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('The role is assigned to users.');
    expect(screen.queryByText('Takes deposits')).not.toBeInTheDocument();
  });
});

describe('SystemConfigPage', () => {
  const SETTINGS: SystemConfigDto[] = [
    { id: 1, key: 'site.name', value: 'COG', category: 'General', description: 'Site name', isEncrypted: false, updatedAt: '' },
    { id: 2, key: 'smtp.password', value: '[ENCRYPTED]', category: 'Mail', description: 'SMTP', isEncrypted: true, updatedAt: '' },
  ];

  it('filters by category while every category stays on offer', async () => {
    config.list.mockResolvedValue(SETTINGS);
    renderAt(<SystemConfigPage />);

    expect(await screen.findByText('site.name')).toBeInTheDocument();
    expect(screen.getByText('[encrypted]')).toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: 'Mail' }));
    expect(screen.queryByText('site.name')).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'General' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Mail' })).toHaveAttribute('aria-pressed', 'true');

    await userEvent.click(screen.getByRole('button', { name: 'All' }));
    expect(screen.getByText('site.name')).toBeInTheDocument();
    expect(config.list).toHaveBeenCalledTimes(1);
  });

  it('says when there are no settings, and when they could not be loaded', async () => {
    config.list.mockResolvedValueOnce([]);
    const { unmount } = renderAt(<SystemConfigPage />);
    expect(await screen.findByText('No settings found.')).toBeInTheDocument();
    unmount();

    config.list.mockRejectedValueOnce(httpError(500));
    renderAt(<SystemConfigPage />);
    expect(await screen.findByRole('alert')).toHaveTextContent('Could not load the settings.');
  });

  it('adds a setting, and requires a key and a category', async () => {
    config.list.mockResolvedValue([]);
    config.upsert.mockResolvedValue(SETTINGS[0]);
    renderAt(<SystemConfigPage />);

    await userEvent.click(await screen.findByRole('button', { name: '+ Add Setting' }));
    expect(screen.getByRole('heading', { name: 'New Setting' })).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Save' }));
    expect(await screen.findAllByText('Required')).toHaveLength(2);

    await userEvent.type(screen.getByLabelText('Key'), 'site.name');
    await userEvent.type(screen.getByLabelText('Value'), 'COG');
    await userEvent.type(screen.getByLabelText('Category'), 'General');
    await userEvent.click(screen.getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(config.upsert.mock.calls[0][0]).toEqual({ key: 'site.name', value: 'COG', category: 'General', description: '', isEncrypted: false }));
    await waitFor(() => expect(screen.queryByRole('heading', { name: 'New Setting' })).not.toBeInTheDocument());
  });

  it('edits an encrypted setting from a blank value, which keeps the current one', async () => {
    config.list.mockResolvedValue(SETTINGS);
    config.upsert.mockResolvedValue(SETTINGS[1]);
    renderAt(<SystemConfigPage />);

    await userEvent.click(await screen.findByRole('button', { name: 'Edit smtp.password' }));
    expect(screen.getByLabelText('Key')).toHaveAttribute('readonly');
    expect(screen.getByLabelText('Value')).toHaveValue('');
    expect(screen.getByText('Leave blank to keep the current value.')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(config.upsert.mock.calls[0][0]).toEqual({ key: 'smtp.password', value: '', category: 'Mail', description: 'SMTP', isEncrypted: true }));
  });

  it('edits a plain setting from its value, then adds a new one from blank', async () => {
    config.list.mockResolvedValue(SETTINGS);
    renderAt(<SystemConfigPage />);

    await userEvent.click(await screen.findByRole('button', { name: 'Edit site.name' }));
    expect(screen.getByLabelText('Value')).toHaveValue('COG');
    await userEvent.click(screen.getByRole('button', { name: 'Cancel' }));

    await userEvent.click(screen.getByRole('button', { name: '+ Add Setting' }));
    expect(screen.getByLabelText('Key')).toHaveValue('');
    expect(screen.getByLabelText('Key')).not.toHaveAttribute('readonly');
  });

  it('shows why a setting was not saved, and not when the form is opened again', async () => {
    config.list.mockResolvedValue(SETTINGS);
    config.upsert.mockRejectedValue(httpError(403));
    renderAt(<SystemConfigPage />);

    await userEvent.click(await screen.findByRole('button', { name: 'Edit site.name' }));
    await userEvent.click(screen.getByRole('button', { name: 'Save' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('You are not allowed to make this change.');

    await userEvent.click(screen.getByRole('button', { name: 'Cancel' }));
    await userEvent.click(screen.getByRole('button', { name: 'Edit site.name' }));
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  });

  it('deletes only after confirmation, and shows a refusal', async () => {
    config.list.mockResolvedValue(SETTINGS);
    config.delete.mockRejectedValue(httpError(404, { error: 'Configuration key not found.', code: 'NOT_FOUND' }));
    const confirm = vi.spyOn(window, 'confirm').mockReturnValueOnce(false).mockReturnValueOnce(true);
    renderAt(<SystemConfigPage />);

    await userEvent.click(await screen.findByRole('button', { name: 'Delete site.name' }));
    expect(confirm).toHaveBeenCalledWith('Delete key "site.name"?');
    expect(config.delete).not.toHaveBeenCalled();
    await userEvent.click(screen.getByRole('button', { name: 'Delete site.name' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Configuration key not found.');
    expect(config.delete.mock.calls[0][0]).toBe('site.name');
  });
});

describe('AuditLogPage', () => {
  const entry = (overrides: Partial<AuditLogDto>): AuditLogDto => ({
    id: 1, userId: 1, username: 'admin', action: 'user.create', entityType: 'User', entityId: '7',
    oldValues: null, newValues: '{"username":"bob"}', ipAddress: '10.0.0.1', occurredAt: '2026-12-07T10:00:00Z', ...overrides,
  });

  it('colours actions and shows a diff, even of a value that is not JSON', async () => {
    config.auditLogs.mockResolvedValue({
      items: [
        entry({}),
        entry({ id: 2, action: 'role.delete', oldValues: 'not json {', newValues: null }),
        entry({ id: 3, action: 'config.upsert', oldValues: null, newValues: null }),
        entry({ id: 4, action: 'user.update' }),
        entry({ id: 5, action: 'login.failed' }),
      ],
      totalCount: 5, page: 1, pageSize: 50, totalPages: 1,
    });
    renderAt(<AuditLogPage />);

    expect(await screen.findByText('user.create')).toHaveClass('bg-green-100');
    expect(screen.getByText('role.delete')).toHaveClass('bg-red-100');
    expect(screen.getByText('config.upsert')).toHaveClass('bg-blue-100');
    expect(screen.getByText('user.update')).toHaveClass('bg-blue-100');
    expect(screen.getByText('login.failed')).toHaveClass('bg-gray-100');
    expect(screen.getAllByRole('button', { name: 'Show diff' })).toHaveLength(4);

    const [first, second] = screen.getAllByRole('button', { name: 'Show diff' });
    await userEvent.click(first);
    expect(screen.getByText(/"username": "bob"/)).toBeInTheDocument();
    expect(screen.getByText('(none)')).toBeInTheDocument();

    // A snapshot that is not JSON used to throw and blank the page.
    await userEvent.click(second);
    expect(screen.getByText('not json {')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Hide' }));
    expect(screen.queryByText('not json {')).not.toBeInTheDocument();
  });

  it('filters by action from the first page, and pages', async () => {
    config.auditLogs.mockImplementation(async (page, _size, action) => ({
      items: [entry({ id: page, entityId: `${action || 'all'}-${page}` })], totalCount: 100, page, pageSize: 50, totalPages: 2,
    }));
    renderAt(<AuditLogPage />);

    expect(await screen.findByText('100 entries total')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Previous' })).toBeDisabled();
    await userEvent.click(screen.getByRole('button', { name: 'Next' }));
    expect(await screen.findByText('User #all-2')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Next' })).toBeDisabled();
    await userEvent.click(screen.getByRole('button', { name: 'Previous' }));
    expect(await screen.findByText('User #all-1')).toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: 'Next' }));
    fireEvent.change(screen.getByLabelText('Filter by action'), { target: { value: 'user.create' } });
    expect(await screen.findByText('User #user.create-1')).toBeInTheDocument();
    expect(config.auditLogs).toHaveBeenLastCalledWith(1, 50, 'user.create');
  });

  it('says when there are no entries, and when the log could not be loaded', async () => {
    config.auditLogs.mockResolvedValueOnce({ items: [], totalCount: 0, page: 1, pageSize: 50, totalPages: 0 });
    const { unmount } = renderAt(<AuditLogPage />);
    expect(await screen.findByText('No audit entries found.')).toBeInTheDocument();
    unmount();

    config.auditLogs.mockRejectedValueOnce(httpError(500));
    renderAt(<AuditLogPage />);
    expect(await screen.findByRole('alert')).toHaveTextContent('Could not load the audit log.');
  });
});
