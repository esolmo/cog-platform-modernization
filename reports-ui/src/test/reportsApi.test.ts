import { describe, it, expect, vi, beforeAll, beforeEach, afterAll } from 'vitest';
import axios, { AxiosError, AxiosHeaders, type AxiosResponse, type InternalAxiosRequestConfig } from 'axios';
import { TOKEN_KEY } from '../lib/session';

// reportsApi's axios instance copies axios.defaults when the module loads, so the fake transport
// is installed first and the module imported after it.
type Reply = { status: number; data?: unknown };
let respond: (config: InternalAxiosRequestConfig) => Reply;
const sent: InternalAxiosRequestConfig[] = [];

let reportsApi: typeof import('../api/reports').reportsApi;
const assign = vi.fn();
const realLocation = window.location;

beforeAll(async () => {
  axios.defaults.adapter = (config): Promise<AxiosResponse> => {
    sent.push(config);
    const { status, data } = respond(config);
    const response: AxiosResponse = { status, statusText: '', data, headers: {}, config };
    return status < 300
      ? Promise.resolve(response)
      : Promise.reject(new AxiosError(`status ${status}`, 'ERR_BAD_RESPONSE', config, null, response));
  };
  // jsdom does not navigate: record where the client sends the user instead.
  Object.defineProperty(window, 'location', { configurable: true, value: { ...realLocation, assign } });
  ({ reportsApi } = await import('../api/reports'));
});

afterAll(() => {
  Object.defineProperty(window, 'location', { configurable: true, value: realLocation });
});

beforeEach(() => {
  sent.length = 0;
  assign.mockReset();
  localStorage.clear();
  respond = () => ({ status: 200, data: [] });
});

const authHeader = (config: InternalAxiosRequestConfig) => AxiosHeaders.from(config.headers).get('Authorization');

describe('reports api client', () => {
  it('sends the stored token as a bearer token, and none without one', async () => {
    await reportsApi.searchAgents(1);
    localStorage.setItem(TOKEN_KEY, 'tok-1');
    await reportsApi.searchAgents(1);

    expect(authHeader(sent[0])).toBeUndefined();
    expect(authHeader(sent[1])).toBe('Bearer tok-1');
  });

  it('on a 401 drops the token and sends the user to sign in', async () => {
    localStorage.setItem(TOKEN_KEY, 'expired');
    respond = () => ({ status: 401 });

    await expect(reportsApi.getWagerActivity('tw1', 'a', 'b')).rejects.toMatchObject({ response: { status: 401 } });
    expect(localStorage.getItem(TOKEN_KEY)).toBeNull();
    expect(assign).toHaveBeenCalledWith('/login');
  });

  it('keeps the session on other failures, such as a 403', async () => {
    localStorage.setItem(TOKEN_KEY, 'tok-1');
    respond = () => ({ status: 403 });

    await expect(reportsApi.searchCustomers(1)).rejects.toMatchObject({ response: { status: 403 } });
    expect(localStorage.getItem(TOKEN_KEY)).toBe('tok-1');
    expect(assign).not.toHaveBeenCalled();
  });

  it.each([
    ['getWagerActivity', () => reportsApi.getWagerActivity('tw1', '2026-11-01', '2026-11-30'), '/reports/wagers',
      { loginId: 'tw1', from: '2026-11-01', to: '2026-11-30' }],
    ['getChangedTransactions (defaults)', () => reportsApi.getChangedTransactions(42), '/reports/transactions',
      { agentId: 42, customerId: 0, from: undefined, to: undefined, includeAgentTransactions: false }],
    ['getChangedTransactions', () => reportsApi.getChangedTransactions(42, 7, 'f', 't', true), '/reports/transactions',
      { agentId: 42, customerId: 7, from: 'f', to: 't', includeAgentTransactions: true }],
    ['searchAgents (defaults)', () => reportsApi.searchAgents(42), '/reports/agents', { agentId: 42, search: '' }],
    ['searchCustomers', () => reportsApi.searchCustomers(42, 'pl'), '/reports/customers', { agentId: 42, search: 'pl' }],
    ['getPackageTracker (defaults)', () => reportsApi.getPackageTracker(), '/reports/packages',
      { viewDepartment: 0, from: undefined, to: undefined, agentDestination: 0 }],
    ['getPackageTracker', () => reportsApi.getPackageTracker(2, 'f', 't', 9), '/reports/packages',
      { viewDepartment: 2, from: 'f', to: 't', agentDestination: 9 }],
  ] as const)('%s asks for %s with its parameters', async (_name, call, url, params) => {
    respond = () => ({ status: 200, data: [{ row: 1 }] });
    await expect(call()).resolves.toEqual([{ row: 1 }]);
    expect(sent[0]).toMatchObject({ method: 'get', url, baseURL: '/api' });
    expect(sent[0].params).toEqual(params);
  });
});
