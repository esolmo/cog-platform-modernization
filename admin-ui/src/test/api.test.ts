// The API layer runs against a fake axios transport, so the real interceptors and URLs are under
// test. The modules are imported after the transport is installed: axios.create() copies the
// default adapter when the client is built, so nothing here may import them statically.
import { describe, it, expect, beforeAll, beforeEach } from 'vitest';
import axios, { AxiosError, AxiosHeaders, type AxiosResponse, type InternalAxiosRequestConfig } from 'axios';
import { useAuthStore } from '../store/authStore';

type Reply = { status: number; data?: unknown } | Error;
type Handler = (config: InternalAxiosRequestConfig) => Reply | Promise<Reply>;

const sent: InternalAxiosRequestConfig[] = [];
let handler: Handler = () => ({ status: 200, data: {} });

const authHeader = (config: InternalAxiosRequestConfig): unknown => AxiosHeaders.from(config.headers).get('Authorization');

async function fakeAdapter(config: InternalAxiosRequestConfig): Promise<AxiosResponse> {
  sent.push(config);
  const reply = await handler(config);
  if (reply instanceof Error) throw reply;
  const response: AxiosResponse = { data: reply.data ?? null, status: reply.status, statusText: '', headers: {}, config };
  if (reply.status >= 400) throw new AxiosError(`HTTP ${reply.status}`, String(reply.status), config, null, response);
  return response;
}

let client: typeof import('../api/client');
let users: typeof import('../api/users');
let roles: typeof import('../api/roles');
let config: typeof import('../api/config');

beforeAll(async () => {
  axios.defaults.adapter = fakeAdapter;
  client = await import('../api/client');
  users = await import('../api/users');
  roles = await import('../api/roles');
  config = await import('../api/config');
});

beforeEach(() => {
  sent.length = 0;
  handler = () => ({ status: 200, data: {} });
  useAuthStore.getState().clearAuth();
});

function signIn(access = 'old-access', refresh = 'old-refresh'): void {
  useAuthStore.getState().setTokens(access, refresh);
}

const refreshes = (): number => sent.filter((c) => c.url === '/api/auth/refresh').length;
const call = (i: number) => ({ method: sent[i].method, url: sent[i].url, params: sent[i].params, data: sent[i].data && JSON.parse(sent[i].data as string) });

describe('apiClient', () => {
  it('sends the access token as a bearer token, and none when signed out', async () => {
    await client.apiClient.get('/users');
    signIn('abc');
    await client.apiClient.get('/users');

    expect(authHeader(sent[0])).toBeFalsy();
    expect(authHeader(sent[1])).toBe('Bearer abc');
    expect(sent[0].baseURL).toBe('/api');
  });

  it('refreshes an expired token once and retries with the new one', async () => {
    signIn();
    handler = (c) => {
      if (c.url === '/api/auth/refresh') return { status: 200, data: { accessToken: 'new-access', refreshToken: 'new-refresh' } };
      return authHeader(c) === 'Bearer new-access' ? { status: 200, data: 'ok' } : { status: 401 };
    };

    await expect(client.apiClient.get('/users')).resolves.toMatchObject({ data: 'ok' });
    expect(JSON.parse(sent[1].data as string)).toEqual({ refreshToken: 'old-refresh' });
    expect(useAuthStore.getState()).toMatchObject({ accessToken: 'new-access', refreshToken: 'new-refresh', isAuthenticated: true });
  });

  it('sends one refresh for requests that fail together (refresh tokens rotate)', async () => {
    signIn();
    handler = async (c) => {
      if (c.url === '/api/auth/refresh') {
        await new Promise((r) => setTimeout(r, 10));
        return { status: 200, data: { accessToken: 'new-access', refreshToken: 'new-refresh' } };
      }
      return authHeader(c) === 'Bearer new-access' ? { status: 200, data: c.url } : { status: 401 };
    };

    const results = await Promise.all(['/a', '/b', '/c'].map((u) => client.apiClient.get(u)));
    expect(results.map((r) => r.data)).toEqual(['/a', '/b', '/c']);
    expect(refreshes()).toBe(1);
  });

  it('rejects, rather than leaves waiting, every request behind a refused refresh', async () => {
    // The old client queued the others and never settled them when the refresh failed.
    signIn();
    handler = (c) => (c.url === '/api/auth/refresh' ? { status: 401 } : { status: 401, data: { error: 'expired' } });

    const outcomes = await Promise.allSettled(['/a', '/b'].map((u) => client.apiClient.get(u)));
    expect(outcomes.map((o) => o.status)).toEqual(['rejected', 'rejected']);
    expect(refreshes()).toBe(1);
    expect(useAuthStore.getState().isAuthenticated).toBe(false);
  });

  it('signs out without refreshing when there is no refresh token', async () => {
    useAuthStore.setState({ accessToken: 'x', refreshToken: null, isAuthenticated: true });
    handler = () => ({ status: 401 });

    await expect(client.apiClient.get('/users')).rejects.toMatchObject({ response: { status: 401 } });
    expect(refreshes()).toBe(0);
    expect(useAuthStore.getState().isAuthenticated).toBe(false);
  });

  it('signs out when the retried request is refused again', async () => {
    signIn();
    handler = (c) => (c.url === '/api/auth/refresh'
      ? { status: 200, data: { accessToken: 'new-access', refreshToken: 'new-refresh' } }
      : { status: 401 });

    await expect(client.apiClient.get('/users')).rejects.toMatchObject({ response: { status: 401 } });
    expect(refreshes()).toBe(1);
    expect(useAuthStore.getState().isAuthenticated).toBe(false);
  });

  it('does not bring a session back when the admin signed out while it was refreshing', async () => {
    signIn();
    let finishRefresh: (reply: Reply) => void = () => {};
    handler = (c) => (c.url === '/api/auth/refresh'
      ? new Promise<Reply>((resolve) => { finishRefresh = resolve; })
      : { status: 401 });

    const request = client.apiClient.get('/users');
    await expect.poll(refreshes).toBe(1);
    useAuthStore.getState().clearAuth();
    finishRefresh({ status: 200, data: { accessToken: 'late-access', refreshToken: 'late-refresh' } });

    await expect(request).rejects.toMatchObject({ response: { status: 401 } });
    expect(useAuthStore.getState()).toMatchObject({ accessToken: null, isAuthenticated: false });
  });

  it.each([403, 404, 500])('passes a %i through without refreshing or signing out', async (status) => {
    signIn();
    handler = () => ({ status });

    await expect(client.apiClient.get('/users')).rejects.toMatchObject({ response: { status } });
    expect(sent).toHaveLength(1);
    expect(useAuthStore.getState().isAuthenticated).toBe(true);
  });

  it('passes a network failure through untouched', async () => {
    signIn();
    handler = () => new Error('socket hang up');
    await expect(client.apiClient.get('/users')).rejects.toThrow('socket hang up');
  });
});

describe('usersApi', () => {
  it('lists, reads, creates, updates, resets a password and deactivates', async () => {
    handler = () => ({ status: 200, data: { ok: true } });

    await users.usersApi.list();
    await users.usersApi.list(2, 50, 'ali');
    await expect(users.usersApi.get(7)).resolves.toEqual({ ok: true });
    await users.usersApi.create({ username: 'bob', password: 'secret12', email: 'b@c.d', firstName: 'B', lastName: 'C', maxAccessLevel: 'Standard', roleIds: [1] });
    await users.usersApi.update(7, { email: 'b@c.d', firstName: 'B', lastName: 'C', maxAccessLevel: 'Admin', isActive: false, roleIds: [] });
    await users.usersApi.resetPassword(7, 'n3w-pass');
    await users.usersApi.delete(7);

    expect(call(0)).toMatchObject({ method: 'get', url: '/users', params: { page: 1, pageSize: 20, search: undefined } });
    expect(call(1).params).toEqual({ page: 2, pageSize: 50, search: 'ali' });
    expect(call(2)).toMatchObject({ method: 'get', url: '/users/7' });
    expect(call(3)).toMatchObject({ method: 'post', url: '/users', data: { username: 'bob', roleIds: [1] } });
    expect(call(4)).toMatchObject({ method: 'put', url: '/users/7', data: { isActive: false } });
    expect(call(5)).toMatchObject({ method: 'post', url: '/users/7/reset-password', data: { newPassword: 'n3w-pass' } });
    expect(call(6)).toMatchObject({ method: 'delete', url: '/users/7' });
  });
});

describe('rolesApi', () => {
  it('lists, reads, lists permissions, creates, updates and deletes', async () => {
    await roles.rolesApi.list();
    await roles.rolesApi.get(3);
    await roles.rolesApi.permissions();
    await roles.rolesApi.create({ name: 'Ops', description: 'd', permissionIds: [1, 2] });
    await roles.rolesApi.update(3, { description: 'd2', isActive: false, permissionIds: [] });
    await roles.rolesApi.delete(3);

    expect(sent.map((c) => `${c.method} ${c.url}`)).toEqual([
      'get /roles', 'get /roles/3', 'get /roles/permissions', 'post /roles', 'put /roles/3', 'delete /roles/3',
    ]);
    expect(call(3).data).toEqual({ name: 'Ops', description: 'd', permissionIds: [1, 2] });
  });
});

describe('configApi', () => {
  it('lists, saves and deletes settings, encoding the key', async () => {
    await config.configApi.list();
    await config.configApi.upsert({ key: 'a/b', value: '', category: 'General', description: '', isEncrypted: true });
    await config.configApi.delete('mail/smtp password');

    expect(call(0)).toMatchObject({ method: 'get', url: '/config' });
    expect(call(1)).toMatchObject({ method: 'put', url: '/config', data: { key: 'a/b', isEncrypted: true } });
    expect(call(2)).toMatchObject({ method: 'delete', url: '/config/mail%2Fsmtp%20password' });
  });

  it('pages the audit log and filters by action only when one is given', async () => {
    await config.configApi.auditLogs(2, 50, 'user.create');
    await config.configApi.auditLogs(1, 50, '');

    expect(call(0)).toMatchObject({ url: '/config/audit', params: { page: 2, pageSize: 50, action: 'user.create' } });
    expect(call(1).params).toEqual({ page: 1, pageSize: 50, action: undefined });
  });
});
