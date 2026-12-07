import { create } from 'zustand';
import { createJSONStorage, persist } from 'zustand/middleware';

/** Roles that may see and post drawing results (lottery-service's DrawingsController). */
export const RESULT_MANAGER_ROLES = ['Admin', 'LotteryManager'] as const;

interface AuthState {
  accessToken: string | null;
  refreshToken: string | null;
  loginName: string | null;
  roles: string[];
  login: (accessToken: string, refreshToken: string, loginName: string, roles: string[]) => void;
  setTokens: (accessToken: string, refreshToken: string) => void;
  logout: () => void;
}

// Tokens live in sessionStorage (one tab, gone when the browser closes), as in the other UIs.
export const useAuthStore = create<AuthState>()(
  persist(
    (set) => ({
      accessToken: null,
      refreshToken: null,
      loginName: null,
      roles: [],
      login: (accessToken, refreshToken, loginName, roles) => set({ accessToken, refreshToken, loginName, roles }),
      setTokens: (accessToken, refreshToken) => set({ accessToken, refreshToken }),
      logout: () => set({ accessToken: null, refreshToken: null, loginName: null, roles: [] }),
    }),
    { name: 'cog-lottery-auth', storage: createJSONStorage(() => sessionStorage) },
  ),
);

/** Whether the roles include one that manages drawing results. The server checks again. */
export function canManageResults(roles: readonly string[]): boolean {
  return roles.some((role) => (RESULT_MANAGER_ROLES as readonly string[]).includes(role));
}
