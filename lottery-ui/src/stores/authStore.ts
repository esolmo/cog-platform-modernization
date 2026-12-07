import { create } from 'zustand';
import { createJSONStorage, persist } from 'zustand/middleware';

/** Roles that may see and post drawing results (lottery-service's DrawingsController). */
export const RESULT_MANAGER_ROLES = ['Admin', 'LotteryManager'] as const;

/** Roles tied to one agent hierarchy or customer account: an Employee holding one is no staff. */
const NON_STAFF_ROLES = ['MasterAgent', 'Agent', 'SubAgent', 'CustomerWeb'];

interface AuthState {
  accessToken: string | null;
  refreshToken: string | null;
  loginName: string | null;
  roles: string[];
  /** auth-service user type: Agent, Customer or Employee (staff). */
  userType: string | null;
  /** auth-service permissions from the user's roles; staff are authorized by these. */
  permissions: string[];
  login: (
    accessToken: string,
    refreshToken: string,
    loginName: string,
    roles: string[],
    userType?: string | null,
    permissions?: string[],
  ) => void;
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
      userType: null,
      permissions: [],
      login: (accessToken, refreshToken, loginName, roles, userType = null, permissions = []) =>
        set({ accessToken, refreshToken, loginName, roles, userType, permissions }),
      setTokens: (accessToken, refreshToken) => set({ accessToken, refreshToken }),
      logout: () => set({ accessToken: null, refreshToken: null, loginName: null, roles: [], userType: null, permissions: [] }),
    }),
    { name: 'cog-lottery-auth', storage: createJSONStorage(() => sessionStorage) },
  ),
);

/**
 * Whether the user manages drawing results and prizes: Admin and LotteryManager by role, and staff
 * (Employee logins) holding Lottery.Manage, e.g. SuperAdmin. The server checks again.
 */
export function canManageResults(
  roles: readonly string[],
  userType: string | null = null,
  permissions: readonly string[] = [],
): boolean {
  if (roles.some((role) => (RESULT_MANAGER_ROLES as readonly string[]).includes(role))) return true;
  const isStaff = userType === 'Employee' && !roles.some((role) => NON_STAFF_ROLES.includes(role));
  return isStaff && permissions.includes('Lottery.Manage');
}
