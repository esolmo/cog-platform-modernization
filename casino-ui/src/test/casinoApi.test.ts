'use strict'

import { describe, it, expect, beforeAll, beforeEach } from 'vitest'
import axios, { AxiosHeaders, type AxiosResponse, type InternalAxiosRequestConfig } from 'axios'
import { useAuthStore } from '@/stores/authStore'
import { apiErrorMessage } from '@/lib/apiError'

// casinoApi is imported only after the fake transport is installed (its axios instance copies
// axios.defaults when created), so nothing in this file may import it statically.

const sent: InternalAxiosRequestConfig[] = []
let reply: unknown = {}

let casinoApi: typeof import('@/api/casinoApi').casinoApi

beforeAll(async () => {
  axios.defaults.adapter = (config): Promise<AxiosResponse> => {
    sent.push(config)
    return Promise.resolve({ status: 200, statusText: '', data: reply, headers: {}, config })
  }
  ;({ casinoApi } = await import('@/api/casinoApi'))
})

beforeEach(() => {
  sent.length = 0
  reply = {}
  useAuthStore.getState().logout()
})

describe('casino api client', () => {
  it('sends the access token as a bearer token, and none while logged out', async () => {
    await casinoApi.getSession()
    useAuthStore.getState().setAuth('tok-1', 'player01', '1001')
    await casinoApi.getSession()

    expect(AxiosHeaders.from(sent[0].headers).get('Authorization')).toBeUndefined()
    expect(AxiosHeaders.from(sent[1].headers).get('Authorization')).toBe('Bearer tok-1')
  })

  it.each([
    ['register', () => casinoApi.register('Alice'), 'post', '/Casino/register', { nickname: 'Alice' }],
    ['getSession', () => casinoApi.getSession(), 'get', '/Casino/session', undefined],
    ['getBalance', () => casinoApi.getBalance(), 'get', '/Casino/balance', undefined],
    ['deposit', () => casinoApi.deposit(25), 'post', '/Casino/deposit', { amount: 25 }],
    ['withdraw', () => casinoApi.withdraw(10.5), 'post', '/Casino/withdraw', { amount: 10.5 }],
  ] as const)('%s calls %s %s', async (_name, call, method, url, body) => {
    reply = { ok: true }
    await expect(call()).resolves.toEqual({ ok: true })
    expect(sent[0]).toMatchObject({ method, url, baseURL: '/api' })
    if (body) expect(JSON.parse(String(sent[0].data))).toEqual(body)
  })
})

describe('apiErrorMessage', () => {
  const refused = (data: unknown) =>
    new axios.AxiosError('failed', 'ERR_BAD_REQUEST', undefined, null, {
      status: 400, statusText: '', headers: {}, config: { headers: new AxiosHeaders() }, data,
    })

  it('prefers the service error, then a ProblemDetails title, then the fallback', () => {
    expect(apiErrorMessage(refused({ error: 'E', title: 'T' }), 'F')).toBe('E')
    expect(apiErrorMessage(refused({ title: 'T' }), 'F')).toBe('T')
    expect(apiErrorMessage(refused(''), 'F')).toBe('F')
    expect(apiErrorMessage(new Error('x'), 'F')).toBe('F')
    expect(apiErrorMessage(undefined, 'F')).toBe('F')
  })
})

