import { describe, it, expect, beforeAll, beforeEach } from 'vitest';
import axios, { AxiosError, AxiosHeaders, type AxiosResponse, type InternalAxiosRequestConfig } from 'axios';
import { useAuthStore } from '../stores/authStore';

// The api client's axios instance is private, so these tests swap the transport: every request
// (through the instance or the bare axios used for refreshes) reaches `respond` below.
type Reply = { status: number; data?: unknown };
let respond: (config: InternalAxiosRequestConfig) => Reply;
const sent: InternalAxiosRequestConfig[] = [];

function adapter(config: InternalAxiosRequestConfig): Promise<AxiosResponse> {
  sent.push(config);
  const { status, data } = respond(config);
  const response: AxiosResponse = { status, statusText: '', data, headers: {}, config };
  if (status >= 200 && status < 300) return Promise.resolve(response);
  return Promise.reject(new AxiosError(`status ${status}`, 'ERR_BAD_RESPONSE', config, null, response));
}

let lotteryApi: typeof import('../api/lottery').lotteryApi;

beforeAll(async () => {
  axios.defaults.adapter = adapter;
  ({ lotteryApi } = await import('../api/lottery'));
});

beforeEach(() => {
  sent.length = 0;
  respond = () => ({ status: 200, data: [] });
  useAuthStore.getState().logout();
});

const authHeader = (config: InternalAxiosRequestConfig) => AxiosHeaders.from(config.headers).get('Authorization');

describe('lottery api client', () => {
  it('sends no Authorization header while logged out', async () => {
    await lotteryApi.getGames();
    expect(sent[0].url).toBe('/lottery/games');
    expect(authHeader(sent[0])).toBeUndefined();
  });

  it('sends the access token as a bearer token', async () => {
    useAuthStore.getState().login('access-1', 'refresh-1', 'player01', ['CustomerWeb']);
    await lotteryApi.getGames();
    expect(authHeader(sent[0])).toBe('Bearer access-1');
  });

  it('on a 401 refreshes once and retries the request with the new token', async () => {
    useAuthStore.getState().login('expired', 'refresh-1', 'player01', ['CustomerWeb']);
    respond = (config) => {
      if (config.url === '/api/auth/refresh') return { status: 200, data: { accessToken: 'fresh', refreshToken: 'refresh-2' } };
      return authHeader(config) === 'Bearer fresh' ? { status: 200, data: [{ id: 1 }] } : { status: 401 };
    };

    await expect(lotteryApi.getMyTickets()).resolves.toEqual([{ id: 1 }]);
    expect(sent.map((c) => c.url)).toEqual(['/lottery/tickets/my', '/api/auth/refresh', '/lottery/tickets/my']);
    expect(JSON.parse(String(sent[1].data))).toEqual({ refreshToken: 'refresh-1' });
    expect(useAuthStore.getState()).toMatchObject({ accessToken: 'fresh', refreshToken: 'refresh-2' });
  });

  it('logs out when the refresh is refused', async () => {
    useAuthStore.getState().login('expired', 'revoked', 'player01', ['CustomerWeb']);
    respond = () => ({ status: 401 });

    await expect(lotteryApi.getGames()).rejects.toMatchObject({ response: { status: 401 } });
    expect(useAuthStore.getState().accessToken).toBeNull();
  });

  it('does not retry a second time when the retried request is refused again', async () => {
    useAuthStore.getState().login('expired', 'refresh-1', 'player01', ['CustomerWeb']);
    respond = (config) => config.url === '/api/auth/refresh'
      ? { status: 200, data: { accessToken: 'still-bad', refreshToken: 'refresh-2' } }
      : { status: 401 };

    await expect(lotteryApi.getGames()).rejects.toMatchObject({ response: { status: 401 } });
    expect(sent.filter((c) => c.url === '/api/auth/refresh')).toHaveLength(1);
    expect(useAuthStore.getState().accessToken).toBeNull();
  });

  it('logs out on a 401 when there is no refresh token', async () => {
    useAuthStore.setState({ accessToken: 'expired', refreshToken: null });
    respond = () => ({ status: 401 });

    await expect(lotteryApi.getGames()).rejects.toBeInstanceOf(AxiosError);
    expect(sent).toHaveLength(1);
    expect(useAuthStore.getState().accessToken).toBeNull();
  });

  it('passes other failures through without logging out', async () => {
    useAuthStore.getState().login('access-1', 'refresh-1', 'player01', ['CustomerWeb']);
    respond = () => ({ status: 422, data: { error: 'Sales closed' } });

    await expect(lotteryApi.purchaseTicket({ drawingDetailId: 1, dateToPlay: '2026-12-01', pickType: 1, picks: [] }))
      .rejects.toMatchObject({ response: { status: 422 } });
    expect(useAuthStore.getState().accessToken).toBe('access-1');
  });

  it.each([
    ['login', () => lotteryApi.login('u', 'p'), 'post', '/auth/login', { loginName: 'u', password: 'p' }],
    ['getRecentResults', () => lotteryApi.getRecentResults(), 'get', '/lottery/drawings/results', undefined],
    ['postResult', () => lotteryApi.postResult(5, '123'), 'put', '/lottery/drawings/5/result', { winningNumbers: '123' }],
    ['correctResult', () => lotteryApi.correctResult(5, '124', 'typo'), 'put', '/lottery/drawings/5/result/correction',
      { winningNumbers: '124', reason: 'typo' }],
    ['gradeDrawing', () => lotteryApi.gradeDrawing(5), 'post', '/lottery/drawings/5/grade', undefined],
    ['getPrizes', () => lotteryApi.getPrizes(), 'get', '/lottery/games/prizes', undefined],
    ['updatePrizes', () => lotteryApi.updatePrizes(2, 500, 80), 'put', '/lottery/games/2/prizes',
      { straightPrizeMultiplier: 500, boxedPrizeMultiplier: 80 }],
    ['getDrawings', () => lotteryApi.getDrawings(2), 'get', '/lottery/games/2/drawings', undefined],
    ['previewPicks', () => lotteryApi.previewPicks({ drawingDetailId: 1, dateToPlay: 'd', pickType: 2, picks: [] }), 'post',
      '/lottery/tickets/preview', { drawingDetailId: 1, dateToPlay: 'd', pickType: 2, picks: [] }],
    ['getTicket', () => lotteryApi.getTicket(41), 'get', '/lottery/tickets/41', undefined],
  ] as const)('%s calls %s %s', async (_name, call, method, url, body) => {
    await call();
    expect(sent[0]).toMatchObject({ method, url, baseURL: '/api' });
    if (body) expect(JSON.parse(String(sent[0].data))).toEqual(body);
  });

  it('asks for 7 days of results by default, and the days given otherwise', async () => {
    await lotteryApi.getRecentResults();
    await lotteryApi.getRecentResults(30);
    expect(sent.map((c) => c.params)).toEqual([{ days: 7 }, { days: 30 }]);
  });

  it('passes the ticket history range as query parameters', async () => {
    await lotteryApi.getMyTickets('2026-11-01', '2026-11-30');
    expect(sent[0].params).toEqual({ from: '2026-11-01', to: '2026-11-30' });
  });

  it('returns the response body', async () => {
    respond = () => ({ status: 200, data: { id: 41, total: 2 } });
    await expect(lotteryApi.getTicket(41)).resolves.toEqual({ id: 41, total: 2 });
  });
});
