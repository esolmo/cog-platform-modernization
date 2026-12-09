// The API layer runs against a fake axios transport, so the real interceptors and URLs are under
// test. The modules are imported after the transport is installed: axios.create() copies the
// default adapter when the client is built, so nothing here may import them statically.
import { describe, it, expect, beforeAll, beforeEach } from 'vitest';
import axios, { AxiosError, AxiosHeaders, type AxiosResponse, type InternalAxiosRequestConfig } from 'axios';
import { useAuthStore } from '../stores/authStore';

type Reply = { status: number; data?: unknown } | Error;
type Handler = (config: InternalAxiosRequestConfig) => Reply | Promise<Reply>;

const sent: InternalAxiosRequestConfig[] = [];
let handler: Handler = () => ({ status: 200, data: {} });

const urlOf = (config: InternalAxiosRequestConfig): string => `${config.baseURL ?? ''}${config.url ?? ''}`;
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
let api: typeof import('../api/accountsApi');
let betting: typeof import('../api/bettingApi');

beforeAll(async () => {
  axios.defaults.adapter = fakeAdapter;
  client = await import('../api/client');
  api = await import('../api/accountsApi');
  betting = await import('../api/bettingApi');
});

beforeEach(() => {
  sent.length = 0;
  handler = () => ({ status: 200, data: {} });
  useAuthStore.getState().clearAuth();
});

function signIn(access = 'old-access', refresh = 'old-refresh'): void {
  useAuthStore.getState().setTokens(access, refresh);
  useAuthStore.getState().setUser(3, 'agent03', ['Agent'], 'Agent', []);
}

const refreshes = (): number => sent.filter((c) => c.url === '/api/auth/refresh').length;

describe('apiClient', () => {
  it('sends the access token as a bearer token, and none when signed out', async () => {
    await client.default.get('/agents');
    signIn('abc');
    await client.default.get('/agents');

    expect(authHeader(sent[0])).toBeFalsy();
    expect(authHeader(sent[1])).toBe('Bearer abc');
  });

  it('refreshes an expired token once and retries with the new one', async () => {
    signIn();
    handler = (config) => {
      if (config.url === '/api/auth/refresh') return { status: 200, data: { accessToken: 'new-access', refreshToken: 'new-refresh' } };
      return authHeader(config) === 'Bearer new-access' ? { status: 200, data: { ok: true } } : { status: 401 };
    };

    const { data } = await client.default.get('/agents');

    expect(data).toEqual({ ok: true });
    expect(JSON.parse(sent[1].data as string)).toEqual({ refreshToken: 'old-refresh' });
    expect(useAuthStore.getState()).toMatchObject({ accessToken: 'new-access', refreshToken: 'new-refresh', isAuthenticated: true });
  });

  it('sends one refresh for requests that fail together (refresh tokens rotate)', async () => {
    signIn();
    let release: () => void = () => {};
    const gate = new Promise<void>((resolve) => { release = resolve; });
    handler = async (config) => {
      if (config.url === '/api/auth/refresh') {
        await gate;
        return { status: 200, data: { accessToken: 'new-access', refreshToken: 'new-refresh' } };
      }
      return authHeader(config) === 'Bearer new-access' ? { status: 200, data: config.url } : { status: 401 };
    };

    const all = Promise.all(['/a', '/b', '/c'].map((url) => client.default.get(url)));
    await new Promise((resolve) => setTimeout(resolve, 10));
    release();

    expect((await all).map((r) => r.data)).toEqual(['/a', '/b', '/c']);
    expect(refreshes()).toBe(1);
  });

  it('does not wedge after a 401 with no refresh token: later requests still go through', async () => {
    // The old client set "refreshing" and returned early without clearing it, so every later
    // 401 queued forever.
    useAuthStore.setState({ accessToken: 'x', refreshToken: null, isAuthenticated: true });
    handler = () => ({ status: 401 });
    await expect(client.default.get('/a')).rejects.toMatchObject({ response: { status: 401 } });
    expect(useAuthStore.getState().isAuthenticated).toBe(false);

    signIn();
    handler = (config) => (config.url === '/api/auth/refresh'
      ? { status: 200, data: { accessToken: 'new-access', refreshToken: 'new-refresh' } }
      : authHeader(config) === 'Bearer new-access' ? { status: 200, data: 'ok' } : { status: 401 });

    await expect(client.default.get('/b')).resolves.toMatchObject({ data: 'ok' });
  });

  it('signs out and keeps the original error when the refresh is refused', async () => {
    signIn();
    handler = (config) => (config.url === '/api/auth/refresh' ? { status: 401 } : { status: 401, data: { title: 'expired' } });

    await expect(client.default.get('/agents')).rejects.toMatchObject({ config: { url: '/agents' }, response: { data: { title: 'expired' } } });
    expect(useAuthStore.getState().isAuthenticated).toBe(false);
  });

  it('does not bring a session back when the user signed out while it was refreshing', async () => {
    signIn();
    let finishRefresh: (reply: Reply) => void = () => {};
    handler = (config) => (config.url === '/api/auth/refresh'
      ? new Promise<Reply>((resolve) => { finishRefresh = resolve; })
      : { status: 401 });

    const request = client.default.get('/agents');
    await expect.poll(refreshes).toBe(1);
    useAuthStore.getState().clearAuth();
    finishRefresh({ status: 200, data: { accessToken: 'late-access', refreshToken: 'late-refresh' } });

    await expect(request).rejects.toMatchObject({ response: { status: 401 } });
    expect(useAuthStore.getState()).toMatchObject({ accessToken: null, refreshToken: null, isAuthenticated: false });
    expect(sent.filter((c) => c.url === '/agents')).toHaveLength(1);
  });

  it('signs out when the retried request is refused again', async () => {
    signIn();
    handler = (config) => (config.url === '/api/auth/refresh'
      ? { status: 200, data: { accessToken: 'new-access', refreshToken: 'new-refresh' } }
      : { status: 401 });

    await expect(client.default.get('/agents')).rejects.toMatchObject({ response: { status: 401 } });
    expect(refreshes()).toBe(1);
    expect(useAuthStore.getState().isAuthenticated).toBe(false);
  });

  it.each([403, 404, 500])('passes a %i through without refreshing or signing out', async (status) => {
    signIn();
    handler = () => ({ status });

    await expect(client.default.get('/agents')).rejects.toMatchObject({ response: { status } });
    expect(sent).toHaveLength(1);
    expect(useAuthStore.getState().isAuthenticated).toBe(true);
  });

  it('passes a network failure through untouched', async () => {
    signIn();
    handler = () => new Error('socket hang up');
    await expect(client.default.get('/agents')).rejects.toThrow('socket hang up');
  });

  it('rejects a 401 that carries no request config without touching the session', async () => {
    signIn();
    const manager = client.default.interceptors.response as unknown as { handlers: { rejected: (e: unknown) => Promise<unknown> }[] };
    const error = new AxiosError('no config', '401', undefined, null, {
      status: 401, statusText: '', headers: {}, config: undefined as never, data: null,
    });

    await expect(manager.handlers[0].rejected(error)).rejects.toBe(error);
    expect(useAuthStore.getState().isAuthenticated).toBe(true);
  });
});

describe('accountsApi', () => {
  const ok = (data: unknown): Handler => () => ({ status: 200, data });

  it.each([
    ['getCustomer', () => api.getCustomer(1), 'get', '/api/customers/1', undefined],
    ['getCustomersByAgent', () => api.getCustomersByAgent(3), 'get', '/api/customers/by-agent/3', { page: 1, pageSize: 25 }],
    ['getCustomers (no search)', () => api.getCustomers(), 'get', '/api/customers', { search: undefined, page: 1, pageSize: 25 }],
    ['getCustomers', () => api.getCustomers('bob', 2, 10), 'get', '/api/customers', { search: 'bob', page: 2, pageSize: 10 }],
    ['getCustomerPermissions', () => api.getCustomerPermissions(1), 'get', '/api/customers/1/permissions', undefined],
    ['getCustomerWagerLimits', () => api.getCustomerWagerLimits(1), 'get', '/api/customers/1/wager-limits', undefined],
    ['getCustomerCasinoLimits', () => api.getCustomerCasinoLimits(1), 'get', '/api/customers/1/casino-limits', undefined],
    ['getCustomerComments', () => api.getCustomerComments(1), 'get', '/api/customers/1/comments', { includeCustomerVisible: false }],
    ['getCustomerFreePlay', () => api.getCustomerFreePlay(1), 'get', '/api/customers/1/free-play', undefined],
    ['listAgents', () => api.listAgents(), 'get', '/api/agents', undefined],
    ['getAgent', () => api.getAgent(3), 'get', '/api/agents/3', undefined],
    ['getSubAgents', () => api.getSubAgents(3), 'get', '/api/agents/3/sub-agents', undefined],
    ['getAgentHierarchy', () => api.getAgentHierarchy(3), 'get', '/api/agents/3/hierarchy', undefined],
    ['getAgentMakeup', () => api.getAgentMakeup(3), 'get', '/api/agents/3/makeup', undefined],
    ['getDistributionHistory', () => api.getDistributionHistory(3), 'get', '/api/agents/3/distribution', { weeksBack: 12 }],
    ['getTransactionsByCustomer', () => api.getTransactionsByCustomer(1), 'get', '/api/transactions/by-customer/1', { page: 1, pageSize: 25 }],
    ['getAgentPositionSummary', () => api.getAgentPositionSummary(), 'get', '/api/agents/position-summary', undefined],
    ['getAgentPosition', () => api.getAgentPosition(3), 'get', '/api/agents/3/position', undefined],
    ['getAgentFigures', () => api.getAgentFigures(3, '2026-12-01', '2026-12-07'), 'get', '/api/agents/3/figures', { from: '2026-12-01', to: '2026-12-07' }],
  ] as const)('%s reads %s %s', async (_name, call, method, url, params) => {
    handler = ok({ id: 1 });
    await expect(call()).resolves.toEqual({ id: 1 });
    expect(sent[0].method).toBe(method);
    expect(urlOf(sent[0])).toBe(url);
    expect(sent[0].params).toEqual(params);
  });

  it.each([
    ['createCustomer', () => api.createCustomer({ loginName: 'x' } as never), 'post', '/api/customers'],
    ['updateCustomer', () => api.updateCustomer(1, { updatedBy: 'me' } as never), 'put', '/api/customers/1'],
    ['updateCreditLimits', () => api.updateCreditLimits(1, { creditLimit: 1 } as never), 'put', '/api/customers/1/credit-limits'],
    ['updateCustomerPermissions', () => api.updateCustomerPermissions(1, { updatedBy: 'me' } as never), 'put', '/api/customers/1/permissions'],
    ['updateCustomerWagerLimits', () => api.updateCustomerWagerLimits(1, { updatedBy: 'me' } as never), 'put', '/api/customers/1/wager-limits'],
    ['updateCustomerCasinoLimits', () => api.updateCustomerCasinoLimits(1, { updatedBy: 'me' } as never), 'put', '/api/customers/1/casino-limits'],
    ['addCustomerComment', () => api.addCustomerComment(1, { body: 'b' } as never), 'post', '/api/customers/1/comments'],
    ['awardFreePlay', () => api.awardFreePlay(1, { amount: 5 } as never), 'post', '/api/customers/1/free-play'],
    ['createAgent', () => api.createAgent({ loginName: 'x' } as never), 'post', '/api/agents'],
    ['updateAgent', () => api.updateAgent(3, { updatedBy: 'me' } as never), 'put', '/api/agents/3'],
    ['updateAgentCreditLimits', () => api.updateAgentCreditLimits(3, { updatedBy: 'me' } as never), 'put', '/api/agents/3/credit-limits'],
    ['moveAgent', () => api.moveAgent(3, { newParentAgentId: 1 } as never), 'post', '/api/agents/3/move'],
    ['createTransaction', () => api.createTransaction({ amount: 5 } as never), 'post', '/api/transactions'],
    ['createBatchTransactions', () => api.createBatchTransactions({ transactions: [] } as never), 'post', '/api/transactions/batch'],
  ] as const)('%s writes %s %s and returns the body', async (_name, call, method, url) => {
    handler = ok({ id: 99 });
    await expect(call()).resolves.toEqual({ id: 99 });
    expect(sent[0].method).toBe(method);
    expect(urlOf(sent[0])).toBe(url);
  });

  it.each([
    ['suspendCustomer', () => api.suspendCustomer(1, 'me'), '/api/customers/1/suspend', { updatedBy: 'me' }],
    ['activateCustomer', () => api.activateCustomer(1, 'me'), '/api/customers/1/activate', { updatedBy: 'me' }],
    ['deactivateAgent', () => api.deactivateAgent(3, 'me'), '/api/agents/3/deactivate', { updatedBy: 'me' }],
    ['verifyTransaction', () => api.verifyTransaction(5, 'me'), '/api/transactions/5/verify', { verifiedBy: 'me' }],
    ['calculateDistribution', () => api.calculateDistribution(3, '2026-12-06', 'me'), '/api/agents/3/distribution/2026-12-06/calculate', { calculatedBy: 'me' }],
    ['confirmDistribution', () => api.confirmDistribution(3, '2026-12-06', 'me'), '/api/agents/3/distribution/2026-12-06/confirm', { confirmedBy: 'me' }],
  ] as const)('%s posts to %s with who did it', async (_name, call, url, params) => {
    await call();
    expect(sent[0].method).toBe('post');
    expect(urlOf(sent[0])).toBe(url);
    expect(sent[0].params).toEqual(params);
  });

  it('getCustomerComments can include customer-visible comments', async () => {
    await api.getCustomerComments(1, true);
    expect(sent[0].params).toEqual({ includeCustomerVisible: true });
  });

  it('encodes a typed login so it cannot change the path', async () => {
    handler = ok({ id: 1 });
    await api.getCustomerByLogin('a/../b?x=1');
    expect(urlOf(sent[0])).toBe('/api/customers/by-login/a%2F..%2Fb%3Fx%3D1');
  });

  it('encodes the week ending in distribution paths', async () => {
    await api.calculateDistribution(3, '2026/12/06', 'me');
    expect(urlOf(sent[0])).toBe('/api/agents/3/distribution/2026%2F12%2F06/calculate');
  });
});

describe('getAgentTransactions', () => {
  it("asks for an agent's transactions in a period, with the filters given", async () => {
    signIn();
    const from = new Date('2026-12-07T05:00:00Z');
    const to = new Date('2026-12-14T05:00:00Z');

    await api.getAgentTransactions(2, { from, to });
    await api.getAgentTransactions(2, { from, to, customerId: 11, categories: ['Deposit', 'FreePlay'], page: 3, pageSize: 20 });

    expect(sent.map((c) => [c.url, c.params])).toEqual([
      ['/transactions/by-agent/2', { from: '2026-12-07T05:00:00.000Z', to: '2026-12-14T05:00:00.000Z', page: 1, pageSize: 50 }],
      ['/transactions/by-agent/2', {
        from: '2026-12-07T05:00:00.000Z', to: '2026-12-14T05:00:00.000Z', customerId: 11, categories: 'Deposit,FreePlay', page: 3, pageSize: 20,
      }],
    ]);
  });
});

describe('getIpReport', () => {
  it('asks for the shared addresses, a player\'s or an address\'s', async () => {
    signIn();

    await api.getIpReport(2, { days: 7 });
    await api.getIpReport(2, { days: 28, customerId: 11 });
    await api.getIpReport(2, { days: 2, ipAddress: '10.0.0.1' });

    expect(sent.map((c) => [c.url, c.params])).toEqual([
      ['/agents/2/ip-report', { days: 7 }],
      ['/agents/2/ip-report', { days: 28, customerId: 11 }],
      ['/agents/2/ip-report', { days: 2, ip: '10.0.0.1' }],
    ]);
  });
});

describe('bettingApi', () => {
  it('asks betting-service for the weekly figures of a period, in a time zone, for one agent when given', async () => {
    signIn('abc');
    const from = new Date('2026-12-07T05:00:00Z');
    const to = new Date('2026-12-14T05:00:00Z');

    await betting.getWeeklyFigures({ from, to, timeZone: 'America/New_York' });
    await betting.getWeeklyFigures({ from, to, timeZone: 'America/New_York', agentId: 4 });

    expect(sent.map((c) => [urlOf(c), c.params])).toEqual([
      ['/betting-api/agent-reports/weekly-figures', { from: '2026-12-07T05:00:00.000Z', to: '2026-12-14T05:00:00.000Z', timeZone: 'America/New_York' }],
      ['/betting-api/agent-reports/weekly-figures', { from: '2026-12-07T05:00:00.000Z', to: '2026-12-14T05:00:00.000Z', timeZone: 'America/New_York', agentId: 4 }],
    ]);
    expect(authHeader(sent[0]!)).toBe('Bearer abc');
  });

  it("lists a customer's bets graded in a period", async () => {
    signIn();
    handler = () => ({ status: 200, data: { items: [{ id: 9 }] } });

    const result = await betting.getSettledWagers(11, new Date('2026-12-07T05:00:00Z'), new Date('2026-12-08T05:00:00Z'));

    expect(result.items).toEqual([{ id: 9 }]);
    expect(urlOf(sent[0]!)).toBe('/betting-api/wagers');
    expect(sent[0]!.params).toEqual({
      customerId: 11, status: 'Settled', from: '2026-12-07T05:00:00.000Z', to: '2026-12-08T05:00:00.000Z', page: 1, pageSize: 200,
    });
  });

  it('asks betting-service for the position, filtered when asked, and for the sports', async () => {
    signIn();
    handler = (config) => ({ status: 200, data: config.url === '/games/sports' ? [{ id: 1, name: 'Football' }] : { games: [] } });

    await betting.getPosition();
    await betting.getPosition({ agentId: 4, sportTypeId: 2 });
    const sports = await betting.getSports();

    expect(sent.map((c) => [urlOf(c), c.params])).toEqual([
      ['/betting-api/agent-reports/position', {}],
      ['/betting-api/agent-reports/position', { agentId: 4, sportTypeId: 2 }],
      ['/betting-api/games/sports', undefined],
    ]);
    expect(sports).toEqual([{ id: 1, name: 'Football' }]);
  });

  it('refreshes an expired token through auth-service and retries on betting-service', async () => {
    signIn();
    handler = (config) => {
      if (config.url === '/api/auth/refresh') return { status: 200, data: { accessToken: 'new-access', refreshToken: 'new-refresh' } };
      return authHeader(config) === 'Bearer new-access' ? { status: 200, data: { items: [] } } : { status: 401 };
    };

    await betting.getSettledWagers(11, new Date(), new Date());

    expect(sent.map((c) => c.url)).toEqual(['/wagers', '/api/auth/refresh', '/wagers']);
    expect(useAuthStore.getState().accessToken).toBe('new-access');
  });

  it('signs the user out when betting-service refuses the refreshed token too', async () => {
    signIn();
    handler = (config) =>
      config.url === '/api/auth/refresh' ? { status: 200, data: { accessToken: 'new-access', refreshToken: 'new-refresh' } } : { status: 401 };

    await expect(betting.getSettledWagers(11, new Date(), new Date())).rejects.toBeInstanceOf(AxiosError);
    expect(useAuthStore.getState().isAuthenticated).toBe(false);
  });
});
