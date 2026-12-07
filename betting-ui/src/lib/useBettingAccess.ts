'use strict'

import { useMemo } from 'react'
import { useAuthStore } from '@/stores/authStore'
import { bettingAccess, type BettingAccess } from './access'

/** The signed-in user's abilities in COG Betting (see bettingAccess). */
export function useBettingAccess(): BettingAccess {
  const roles = useAuthStore((s) => s.roles)
  const permissions = useAuthStore((s) => s.permissions)
  const userType = useAuthStore((s) => s.userType)
  return useMemo(() => bettingAccess({ roles, permissions, userType }), [roles, permissions, userType])
}
