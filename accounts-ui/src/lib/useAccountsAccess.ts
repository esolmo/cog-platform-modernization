import { useMemo } from 'react';
import { useAuthStore } from '../stores/authStore';
import { accountsAccess, type AccountsAccess } from './access';

/** The signed-in user's abilities in COG Accounts (see accountsAccess). */
export function useAccountsAccess(): AccountsAccess {
  const roles = useAuthStore((s) => s.roles);
  const permissions = useAuthStore((s) => s.permissions);
  const userType = useAuthStore((s) => s.userType);
  return useMemo(() => accountsAccess({ roles, permissions, userType }), [roles, permissions, userType]);
}
