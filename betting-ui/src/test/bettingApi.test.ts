// @vitest-environment jsdom
// The API layer runs against a fake axios transport, so the real interceptors and URLs are under
// test. The modules are imported after the transport is installed: axios.create() copies the
// default adapter when the client is built, so nothing here may import them statically.
import { describe, it, expect, beforeAll, beforeEach } from 'vitest'
import axios, { AxiosError, AxiosHeaders, type AxiosResponse, type InternalAxiosRequestConfig } from 'axios'
import { useAuthStore } from '@/stores/authStore'

type Reply = { status: number; data?: unknown } | Error
type Handler = (config: InternalAxiosRequestConfig) => Reply | Promise<Reply>

const sent: InternalAxiosRequestConfig[] = []
let handler: Handler = () => ({ status: 200, data: {} })

function urlOf(config: InternalAxiosRequestConfig): string {
  return `${config.baseURL ?? ''}${config.url ?? ''}`
}

async function fakeAdapter(config: InternalAxiosRequestConfig): Promise<AxiosResponse> {
  sent.push(config)
  const reply = await handler(config)
  if (reply instanceof Error) throw reply
  const response: AxiosResponse = {
    data: reply.data ?? null, status: reply.status, statusText: '', headers: {}, config,
  }
  if (reply.status >= 400) {
    throw new AxiosError(`HTTP ${reply.status}`, String(reply.status), config, null, response)
  }
  return response
}

let client: typeof import('@/api/client')
let api: typeof import('@/api/bettingApi')['bettingApi']
let accounts: typeof import('@/api/accountsApi')['accountsApi']

beforeAll(async () => {
  axios.defaults.adapter = fakeAdapter
  client = await import('@/api/client')
  api = (await import('@/api/bettingApi')).bettingApi
  accounts = (await import('@/api/accountsApi')).accountsApi
})

beforeEach(() => {
  sent.length = 0
  handler = () => ({ status: 200, data: {} })
  useAuthStore.getState().logout()
})

function signIn(access = 'old-access', refresh = 'old-refresh'): void {
  useAuthStore.getState().login(access, refresh, 5, 'agent5', ['Agent'], 'Agent', [])
}

const authHeader = (config: InternalAxiosRequestConfig): unknown =>
  AxiosHeaders.from(config.headers).get('Authorization')

describe('apiClient', () => {
  it('sends the access token as a bearer token', async () => {
    signIn('abc')
    await client.apiClient.get('/games')
    expect(authHeader(sent[0])).toBe('Bearer abc')
    expect(urlOf(sent[0])).toBe('/api/games')
  })

  it('sends no Authorization header when signed out', async () => {
    await client.apiClient.get('/games')
    expect(authHeader(sent[0])).toBeFalsy()
  })

  it('refreshes an expired token once and retries the request with the new one', async () => {
    signIn()
    handler = (config) => {
      if (config.url === '/api/auth/refresh') return { status: 200, data: { accessToken: 'new-access', refreshToken: 'new-refresh' } }
      return authHeader(config) === 'Bearer new-access' ? { status: 200, data: { ok: true } } : { status: 401 }
    }

    const { data } = await client.apiClient.get('/games')

    expect(data).toEqual({ ok: true })
    expect(sent.map((c) => c.url)).toEqual(['/games', '/api/auth/refresh', '/games'])
    expect(JSON.parse(sent[1].data as string)).toEqual({ refreshToken: 'old-refresh' })
    expect(useAuthStore.getState()).toMatchObject({ accessToken: 'new-access', refreshToken: 'new-refresh', isAuthenticated: true })
  })

  it('sends one refresh for requests that fail together (refresh tokens rotate)', async () => {
    signIn()
    let releaseRefresh: () => void = () => {}
    const refreshGate = new Promise<void>((resolve) => { releaseRefresh = resolve })
    handler = async (config) => {
      if (config.url === '/api/auth/refresh') {
        await refreshGate
        return { status: 200, data: { accessToken: 'new-access', refreshToken: 'new-refresh' } }
      }
      return authHeader(config) === 'Bearer new-access' ? { status: 200, data: config.url } : { status: 401 }
    }

    const all = Promise.all([client.apiClient.get('/a'), client.apiClient.get('/b'), client.apiClient.get('/c')])
    await new Promise((resolve) => setTimeout(resolve, 10))
    releaseRefresh()
    const results = await all

    expect(results.map((r) => r.data)).toEqual(['/a', '/b', '/c'])
    expect(sent.filter((c) => c.url === '/api/auth/refresh')).toHaveLength(1)
  })

  it('refreshes again for a later expiry once the first refresh has finished', async () => {
    signIn()
    let issued = 0
    handler = (config) => {
      if (config.url === '/api/auth/refresh') { issued += 1; return { status: 200, data: { accessToken: `t${issued}`, refreshToken: `r${issued}` } } }
      return authHeader(config) === `Bearer t${issued}` && issued > 0 ? { status: 200 } : { status: 401 }
    }

    await client.apiClient.get('/a')
    useAuthStore.getState().setTokens('expired', 'r1')
    await client.apiClient.get('/b')

    expect(sent.filter((c) => c.url === '/api/auth/refresh')).toHaveLength(2)
  })

  it('signs the user out when there is no refresh token to use', async () => {
    useAuthStore.setState({ accessToken: 'x', refreshToken: null, isAuthenticated: true })
    handler = () => ({ status: 401 })

    await expect(client.apiClient.get('/games')).rejects.toMatchObject({ response: { status: 401 } })

    expect(useAuthStore.getState().isAuthenticated).toBe(false)
    expect(sent.some((c) => c.url === '/api/auth/refresh')).toBe(false)
  })

  it('signs the user out and keeps the original error when the refresh is refused', async () => {
    signIn()
    handler = (config) => (config.url === '/api/auth/refresh' ? { status: 401 } : { status: 401, data: { title: 'expired' } })

    await expect(client.apiClient.get('/games')).rejects.toMatchObject({
      config: { url: '/games' }, response: { status: 401, data: { title: 'expired' } },
    })
    expect(useAuthStore.getState().isAuthenticated).toBe(false)
  })

  it('signs the user out when the retried request is refused again', async () => {
    signIn()
    handler = (config) => (config.url === '/api/auth/refresh'
      ? { status: 200, data: { accessToken: 'new-access', refreshToken: 'new-refresh' } }
      : { status: 401 })

    await expect(client.apiClient.get('/games')).rejects.toMatchObject({ response: { status: 401 } })

    expect(sent.filter((c) => c.url === '/api/auth/refresh')).toHaveLength(1)
    expect(sent.filter((c) => c.url === '/games')).toHaveLength(2)
    expect(useAuthStore.getState().isAuthenticated).toBe(false)
  })

  it.each([403, 404, 500])('passes a %i through without refreshing or signing out', async (status) => {
    signIn()
    handler = () => ({ status })

    await expect(client.apiClient.get('/games')).rejects.toMatchObject({ response: { status } })

    expect(sent).toHaveLength(1)
    expect(useAuthStore.getState().isAuthenticated).toBe(true)
  })

  it('passes a network failure (no response) through untouched', async () => {
    signIn()
    handler = () => new Error('socket hang up')

    await expect(client.apiClient.get('/games')).rejects.toThrow('socket hang up')
    expect(useAuthStore.getState().isAuthenticated).toBe(true)
  })

  it('rejects a 401 that carries no request config without touching the session', async () => {
    signIn()
    const rejected = client.apiClient.interceptors.response as unknown as {
      handlers: { rejected: (e: unknown) => Promise<unknown> }[]
    }
    const error = new AxiosError('no config', '401', undefined, null, {
      status: 401, statusText: '', headers: {}, config: undefined as never, data: null,
    })

    await expect(rejected.handlers[0].rejected(error)).rejects.toBe(error)
    expect(useAuthStore.getState().isAuthenticated).toBe(true)
  })
})

describe('accountsClient', () => {
  it("reads a customer's account from accounts-service with the user's token", async () => {
    signIn('abc')
    handler = () => ({ status: 200, data: { id: 2, loginName: 'player01' } })

    expect(await accounts.getAccount(2)).toEqual({ id: 2, loginName: 'player01' })
    expect(urlOf(sent[0])).toBe('/accounts-api/customers/2')
    expect(authHeader(sent[0])).toBe('Bearer abc')
  })

  it('refreshes an expired token through auth-service and retries on accounts-service', async () => {
    signIn()
    handler = (config) => {
      if (config.url === '/api/auth/refresh') return { status: 200, data: { accessToken: 'new-access', refreshToken: 'new-refresh' } }
      return authHeader(config) === 'Bearer new-access' ? { status: 200, data: { id: 2 } } : { status: 401 }
    }

    await accounts.getAccount(2)

    expect(sent.map(urlOf)).toEqual(['/accounts-api/customers/2', '/api/auth/refresh', '/accounts-api/customers/2'])
  })

  it("reads a customer's betting limits", async () => {
    signIn('abc')
    handler = () => ({ status: 200, data: { customerId: 2, maxStraightWager: 500 } })

    expect(await accounts.getWagerLimits(2)).toEqual({ customerId: 2, maxStraightWager: 500 })
    expect(urlOf(sent[0])).toBe('/accounts-api/customers/2/wager-limits')
  })

  it("reads a customer's transactions, in a period and without the wagers when asked", async () => {
    signIn('abc')
    handler = () => ({ status: 200, data: { items: [], totalCount: 0 } })

    await accounts.getTransactions(2)
    await accounts.getTransactions(2, {
      from: new Date('2026-12-07T05:00:00Z'), to: new Date('2026-12-14T05:00:00Z'), excludeWagers: true, page: 2, pageSize: 200,
    })

    expect(sent.map((c) => [urlOf(c), c.params])).toEqual([
      ['/accounts-api/transactions/by-customer/2', { page: 1, pageSize: 25 }],
      ['/accounts-api/transactions/by-customer/2', {
        from: '2026-12-07T05:00:00.000Z', to: '2026-12-14T05:00:00.000Z', excludeWagers: true, page: 2, pageSize: 200,
      }],
    ])
  })

  it('signs the user out when accounts-service refuses the refreshed token too', async () => {
    signIn()
    handler = (config) =>
      config.url === '/api/auth/refresh' ? { status: 200, data: { accessToken: 'new-access', refreshToken: 'new-refresh' } } : { status: 401 }

    await expect(accounts.getAccount(2)).rejects.toMatchObject({ response: { status: 401 } })
    expect(useAuthStore.getState().isAuthenticated).toBe(false)
  })
})

describe('bettingApi', () => {
  const ok = (data: unknown): Handler => () => ({ status: 200, data })

  it.each([
    ['getSportTypes', () => api.getSportTypes(), 'get', '/api/games/sports', undefined],
    ['getGame', () => api.getGame(7), 'get', '/api/games/7', undefined],
    ['getTeasers', () => api.getTeasers(), 'get', '/api/teasers', undefined],
    ['getCustomerTeasers', () => api.getCustomerTeasers(9), 'get', '/api/customers/9/teasers', undefined],
    ['getWager', () => api.getWager(3), 'get', '/api/wagers/3', undefined],
    ['getAllSportTypes', () => api.getAllSportTypes(), 'get', '/api/games/sports', { includeInactive: true }],
    ['getAgentLines', () => api.getAgentLines(11, 5), 'get', '/api/lines/11', { agentId: 5 }],
    ['getShade', () => api.getShade(11, 5), 'get', '/api/lines/11/shade/5', undefined],
  ] as const)('%s reads %s %s', async (_name, call, method, url, params) => {
    handler = ok({ id: 1 })

    await expect(call()).resolves.toEqual({ id: 1 })

    expect(sent[0].method).toBe(method)
    expect(urlOf(sent[0])).toBe(url)
    expect(sent[0].params).toEqual(params)
  })

  it('getGames sends its filters as query parameters', async () => {
    handler = ok({ items: [] })
    await api.getGames({ sportTypeId: 2, status: 'Postponed', page: 3, pageSize: 25 })
    expect(urlOf(sent[0])).toBe('/api/games')
    expect(sent[0].params).toEqual({ sportTypeId: 2, status: 'Postponed', page: 3, pageSize: 25 })
  })

  it('pages wagers by customer and pending wagers by agent, with defaults', async () => {
    handler = ok({ items: [] })
    await api.getWagersByCustomer(9)
    await api.getWagersByCustomer(9, { page: 2, pageSize: 10 })
    await api.getWagersByCustomer(9, {
      status: 'settled', from: new Date('2026-12-07T05:00:00Z'), to: new Date('2026-12-14T05:00:00Z'), pageSize: 200,
    })
    await api.getPendingWagers(5)
    await api.getPendingWagers(5, 4, 20)

    expect(sent.map((c) => [urlOf(c), c.params])).toEqual([
      ['/api/wagers', { customerId: 9, page: 1, pageSize: 25 }],
      ['/api/wagers', { customerId: 9, page: 2, pageSize: 10 }],
      ['/api/wagers', {
        customerId: 9, status: 'settled', from: '2026-12-07T05:00:00.000Z', to: '2026-12-14T05:00:00.000Z', page: 1, pageSize: 200,
      }],
      ['/api/wagers/pending', { agentId: 5, page: 1, pageSize: 50 }],
      ['/api/wagers/pending', { agentId: 5, page: 4, pageSize: 20 }],
    ])
  })

  it.each([
    ['quoteWager', () => api.quoteWager({ customerId: 1 } as never), 'post', '/api/wagers/quote'],
    ['createWager', () => api.createWager({ customerId: 1 } as never), 'post', '/api/wagers'],
    ['createSportType', () => api.createSportType({ name: 'N' } as never), 'post', '/api/games/sports'],
    ['updateSportType', () => api.updateSportType(4, { name: 'N' } as never), 'put', '/api/games/sports/4'],
    ['createGame', () => api.createGame({ homeTeam: 'H' } as never), 'post', '/api/games'],
    ['updateGame', () => api.updateGame(7, { homeTeam: 'H' } as never), 'put', '/api/games/7'],
    ['updateGameStatus', () => api.updateGameStatus(7, { status: 'Final' }), 'patch', '/api/games/7/status'],
    ['addPeriod', () => api.addPeriod(7, { periodDescription: 'Q1', periodNumber: 1 }), 'post', '/api/games/7/periods'],
    ['gradeGame', () => api.gradeGame(7, { periods: [] } as never), 'post', '/api/games/7/grade'],
  ] as const)('%s writes %s %s and returns the body', async (_name, call, method, url) => {
    handler = ok({ id: 99 })

    await expect(call()).resolves.toEqual({ id: 99 })

    expect(sent[0].method).toBe(method)
    expect(urlOf(sent[0])).toBe(url)
    expect(JSON.parse(sent[0].data as string)).toBeTypeOf('object')
  })

  it.each([
    ['cancelWager', () => api.cancelWager(3), 'delete', '/api/wagers/3'],
    ['deleteGame', () => api.deleteGame(7), 'delete', '/api/games/7'],
    ['removePeriod', () => api.removePeriod(7, 70), 'delete', '/api/games/7/periods/70'],
    ['setSpread', () => api.setSpread(70, { spread: -3, juice: -110 }), 'put', '/api/lines/70/spread'],
    ['setMoneyLine', () => api.setMoneyLine(70, { homeMoneyLine: -150, awayMoneyLine: 130 }), 'put', '/api/lines/70/moneyline'],
    ['setTotal', () => api.setTotal(70, { total: 47.5, overJuice: -110, underJuice: -110 }), 'put', '/api/lines/70/total'],
    ['applyShade', () => api.applyShade(70, { agentId: 5 } as never), 'post', '/api/lines/70/shade'],
    ['removeShade', () => api.removeShade(70, 5), 'delete', '/api/lines/70/shade/5'],
  ] as const)('%s sends %s %s and resolves to nothing', async (_name, call, method, url) => {
    await expect(call()).resolves.toBeUndefined()
    expect(sent[0].method).toBe(method)
    expect(urlOf(sent[0])).toBe(url)
  })

  it('setSpread sends the spread and price it was given', async () => {
    await api.setSpread(70, { spread: -3.5, juice: -115 })
    expect(JSON.parse(sent[0].data as string)).toEqual({ spread: -3.5, juice: -115 })
  })

  describe('getShade', () => {
    it('is null when the agent has no shade of its own (404)', async () => {
      handler = () => ({ status: 404 })
      await expect(api.getShade(11, 5)).resolves.toBeNull()
    })

    it('passes on any other failure', async () => {
      handler = () => ({ status: 500 })
      await expect(api.getShade(11, 5)).rejects.toMatchObject({ response: { status: 500 } })
    })
  })

  describe('findCustomer', () => {
    it('opens digits as an id first', async () => {
      handler = ok({ id: 42 })
      await expect(api.findCustomer(' 42 ')).resolves.toEqual({ id: 42 })
      expect(sent.map(urlOf)).toEqual(['/api/customers/42'])
    })

    it('falls back to the login when no customer has that id', async () => {
      handler = (config) => (config.url === '/customers/42' ? { status: 404 } : { status: 200, data: { id: 7, loginName: '42' } })
      await expect(api.findCustomer('42')).resolves.toEqual({ id: 7, loginName: '42' })
      expect(sent.map(urlOf)).toEqual(['/api/customers/42', '/api/customers/lookup'])
      expect(sent[1].params).toEqual({ login: '42' })
    })

    it('does not fall back when the id lookup fails for another reason', async () => {
      handler = () => ({ status: 403 })
      await expect(api.findCustomer('42')).rejects.toMatchObject({ response: { status: 403 } })
      expect(sent).toHaveLength(1)
    })

    it('looks a login up by name, trimmed', async () => {
      handler = ok({ id: 8 })
      await api.findCustomer('  bob ')
      expect(urlOf(sent[0])).toBe('/api/customers/lookup')
      expect(sent[0].params).toEqual({ login: 'bob' })
    })

    it.each(['0', '0123', '1234567890'])('treats %s as a login, not an id', async (text) => {
      handler = ok({ id: 8 })
      await api.findCustomer(text)
      expect(urlOf(sent[0])).toBe('/api/customers/lookup')
    })
  })
})
