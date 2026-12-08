'use strict'

import { describe, it, expect, beforeAll, beforeEach } from 'vitest'
import axios, { AxiosHeaders, type AxiosResponse, type InternalAxiosRequestConfig } from 'axios'
import { useAuthStore } from '@/stores/authStore'
import { apiErrorMessage } from '@/lib/apiError'

// casinoApi is imported only after the fake transport is installed (its axios instance copies
// axios.defaults when created), so nothing in this file may import it statically.

const sent: InternalAxiosRequestConfig[] = []
let reply: unknown = {}
let replyStatus = 200

let casinoApi: typeof import('@/api/casinoApi').casinoApi

beforeAll(async () => {
  axios.defaults.adapter = (config): Promise<AxiosResponse> => {
    sent.push(config)
    return Promise.resolve({ status: replyStatus, statusText: '', data: reply, headers: {}, config })
  }
  ;({ casinoApi } = await import('@/api/casinoApi'))
})

beforeEach(() => {
  sent.length = 0
  reply = {}
  replyStatus = 200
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
  ] as const)('%s calls %s %s', async (_name, call, method, url, body) => {
    reply = { ok: true }
    await expect(call()).resolves.toEqual({ ok: true })
    expect(sent[0]).toMatchObject({ method, url, baseURL: '/api' })
    if (body) expect(JSON.parse(String(sent[0].data))).toEqual(body)
  })
})

describe('transfers', () => {
  it.each([
    ['deposit', () => casinoApi.deposit(25), '/Casino/deposit', { amount: 25 }],
    ['withdraw', () => casinoApi.withdraw(10.5), '/Casino/withdraw', { amount: 10.5 }],
  ] as const)('%s posts the amount and reports a completed transfer', async (_name, call, url, body) => {
    reply = { success: true, availableBalance: 1, casinoBalance: 2 }

    await expect(call()).resolves.toEqual({ status: 'completed', result: reply })
    expect(sent[0]).toMatchObject({ method: 'post', url })
    expect(JSON.parse(String(sent[0].data))).toEqual(body)
  })

  it('reports a 202 as a transfer still in flight, with the service message', async () => {
    replyStatus = 202
    reply = { error: 'Your chip sale is still being confirmed.', code: 'TRANSFER_PENDING' }

    await expect(casinoApi.withdraw(5)).resolves.toEqual({ status: 'pending', message: 'Your chip sale is still being confirmed.' })
  })

  it('a 202 without a message still says the transfer is in flight', async () => {
    replyStatus = 202
    reply = ''

    await expect(casinoApi.deposit(5)).resolves.toEqual({
      status: 'pending', message: 'Your transfer is being processed; support will complete it.',
    })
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

