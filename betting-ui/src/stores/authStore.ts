'use strict'

import { create } from 'zustand'
import { createJSONStorage, persist } from 'zustand/middleware'

// Tokens live in sessionStorage, not localStorage (review finding #15): they are scoped to
// one tab, gone when the browser closes, and never shared with other tabs. Remove any copy an
// older build left behind in localStorage.
const AUTH_STORAGE_KEY = 'cog-auth'
if (typeof localStorage !== 'undefined') localStorage.removeItem(AUTH_STORAGE_KEY)

interface AuthState {
  accessToken: string | null
  refreshToken: string | null
  agentId: number | null
  loginName: string | null
  roles: string[]
  isAuthenticated: boolean
  login: (accessToken: string, refreshToken: string, agentId: number, loginName: string, roles: string[]) => void
  logout: () => void
  setTokens: (accessToken: string, refreshToken: string) => void
}

export const useAuthStore = create<AuthState>()(
  persist(
    (set) => ({
      accessToken: null,
      refreshToken: null,
      agentId: null,
      loginName: null,
      roles: [],
      isAuthenticated: false,

      login: (accessToken, refreshToken, agentId, loginName, roles) =>
        set({ accessToken, refreshToken, agentId, loginName, roles, isAuthenticated: true }),

      logout: () =>
        set({ accessToken: null, refreshToken: null, agentId: null, loginName: null, roles: [], isAuthenticated: false }),

      setTokens: (accessToken, refreshToken) =>
        set({ accessToken, refreshToken }),
    }),
    {
      name: AUTH_STORAGE_KEY,
      storage: createJSONStorage(() => sessionStorage),
      partialize: (state) => ({
        accessToken: state.accessToken,
        refreshToken: state.refreshToken,
        agentId: state.agentId,
        loginName: state.loginName,
        roles: state.roles,
        isAuthenticated: state.isAuthenticated,
      }),
    }
  )
)
