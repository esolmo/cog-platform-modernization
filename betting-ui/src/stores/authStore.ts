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
  /** auth-service user type: Agent, Customer or Employee (staff). */
  userType: string | null
  /** auth-service permissions from the user's roles; staff are authorized by these. */
  permissions: string[]
  isAuthenticated: boolean
  login: (
    accessToken: string,
    refreshToken: string,
    agentId: number | null,
    loginName: string,
    roles: string[],
    userType?: string | null,
    permissions?: string[],
  ) => void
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
      userType: null,
      permissions: [],
      isAuthenticated: false,

      login: (accessToken, refreshToken, agentId, loginName, roles, userType = null, permissions = []) =>
        set({ accessToken, refreshToken, agentId, loginName, roles, userType, permissions, isAuthenticated: true }),

      logout: () =>
        set({
          accessToken: null, refreshToken: null, agentId: null, loginName: null, roles: [],
          userType: null, permissions: [], isAuthenticated: false,
        }),

      setTokens: (accessToken, refreshToken) =>
        set({ accessToken, refreshToken }),
    }),
    {
      name: AUTH_STORAGE_KEY,
      storage: createJSONStorage(() => sessionStorage),
      // v1 added userType and permissions, which staff are authorized by: a session saved before
      // them (and a staff session that stored its user id as an agent id) signs in again.
      version: 1,
      migrate: () => ({
        accessToken: null, refreshToken: null, agentId: null, loginName: null, roles: [],
        userType: null, permissions: [], isAuthenticated: false,
      }),
      partialize: (state) => ({
        accessToken: state.accessToken,
        refreshToken: state.refreshToken,
        agentId: state.agentId,
        loginName: state.loginName,
        roles: state.roles,
        userType: state.userType,
        permissions: state.permissions,
        isAuthenticated: state.isAuthenticated,
      }),
    }
  )
)
