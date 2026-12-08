'use strict'

import axios from 'axios'
import type { ApiError, CasinoPlayer, CasinoSession, CasinoBalance, TransferOutcome, TransferResult } from '@/types/casino'
import { useAuthStore } from '@/stores/authStore'

const client = axios.create({ baseURL: '/api' })

client.interceptors.request.use((config) => {
  const token = useAuthStore.getState().accessToken
  if (token) config.headers.Authorization = `Bearer ${token}`
  return config
})

const PENDING_FALLBACK = 'Your transfer is being processed; support will complete it.'

function transfer(path: string, amount: number): Promise<TransferOutcome> {
  return client.post<TransferResult | Partial<ApiError>>(path, { amount }).then((r) =>
    r.status === 202
      ? { status: 'pending', message: (r.data as Partial<ApiError>).error || PENDING_FALLBACK }
      : { status: 'completed', result: r.data as TransferResult }
  )
}

export const casinoApi = {
  register: (nickname: string): Promise<CasinoPlayer> =>
    client.post<CasinoPlayer>('/Casino/register', { nickname }).then((r) => r.data),

  getSession: (): Promise<CasinoSession> =>
    client.get<CasinoSession>('/Casino/session').then((r) => r.data),

  getBalance: (): Promise<CasinoBalance> =>
    client.get<CasinoBalance>('/Casino/balance').then((r) => r.data),

  deposit: (amount: number): Promise<TransferOutcome> => transfer('/Casino/deposit', amount),

  withdraw: (amount: number): Promise<TransferOutcome> => transfer('/Casino/withdraw', amount),
}
