'use strict'

import { create } from 'zustand'
import { createJSONStorage, persist } from 'zustand/middleware'

// Tokens live in sessionStorage, not localStorage (review finding #15): they are scoped to
// one tab, gone when the browser closes, and never shared with other tabs. Remove any copy an
// older build left behind in localStorage.
const AUTH_STORAGE_KEY = 'cog-casino-auth'
if (typeof localStorage !== 'undefined') localStorage.removeItem(AUTH_STORAGE_KEY)

interface AuthState {
  accessToken: string | null
  loginName: string | null
  customerId: string | null
  setAuth: (token: string, loginName: string, customerId: string) => void
  logout: () => void
}

export const useAuthStore = create<AuthState>()(
  persist(
    (set) => ({
      accessToken: null,
      loginName: null,
      customerId: null,
      setAuth: (accessToken, loginName, customerId) =>
        set({ accessToken, loginName, customerId }),
      logout: () => set({ accessToken: null, loginName: null, customerId: null }),
    }),
    { name: AUTH_STORAGE_KEY, storage: createJSONStorage(() => sessionStorage) }
  )
)
