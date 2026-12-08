'use strict'

import axios, { type AxiosError, type AxiosInstance, type InternalAxiosRequestConfig } from 'axios'
import { useAuthStore } from '@/stores/authStore'


// One refresh at a time: auth-service rotates refresh tokens and treats a reused one as stolen,
// so requests that fail together wait for the same refresh instead of each sending one.
let refreshInFlight: Promise<string> | null = null

export function refreshAccessToken(refreshToken: string): Promise<string> {
  refreshInFlight ??= axios
    .post<{ accessToken: string; refreshToken: string }>('/api/auth/refresh', { refreshToken })
    .then(({ data }) => {
      useAuthStore.getState().setTokens(data.accessToken, data.refreshToken)
      return data.accessToken
    })
    .finally(() => {
      refreshInFlight = null
    })
  return refreshInFlight
}

/**
 * A client for one of the platform's APIs, signed in as the current user. An expired access
 * token is refreshed once and the request retried; a retried request that is refused again comes
 * back through here with _retry set. When nothing can help (no refresh token, the refresh
 * refused, or a second 401) the user signs in again.
 */
function signedInClient(baseURL: string): AxiosInstance {
  const client = axios.create({ baseURL, headers: { 'Content-Type': 'application/json' } })

  client.interceptors.request.use((config) => {
    const token = useAuthStore.getState().accessToken
    if (token) {
      config.headers.Authorization = `Bearer ${token}`
    }
    return config
  })

  client.interceptors.response.use(
    (response) => response,
    async (error: AxiosError) => {
      const original = error.config as (InternalAxiosRequestConfig & { _retry?: boolean }) | undefined
      if (error.response?.status !== 401 || !original) return Promise.reject(error)

      const refreshToken = useAuthStore.getState().refreshToken
      if (original._retry || !refreshToken) {
        useAuthStore.getState().logout()
        return Promise.reject(error)
      }

      original._retry = true
      let accessToken: string
      try {
        accessToken = await refreshAccessToken(refreshToken)
      } catch {
        useAuthStore.getState().logout()
        return Promise.reject(error)
      }
      original.headers.Authorization = `Bearer ${accessToken}`
      return client(original)
    }
  )
  return client
}

/** betting-service (and, under /api/auth, auth-service). */
export const apiClient: AxiosInstance = signedInClient('/api')

/**
 * accounts-service, for a player's own balance and limits. The host routes /accounts-api/* to
 * accounts-service's /api/* (vite dev server, demo nginx).
 */
export const accountsClient: AxiosInstance = signedInClient('/accounts-api')
