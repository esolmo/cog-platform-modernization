'use strict'

import { useCallback } from 'react'
import { useNavigate } from 'react-router-dom'
import { useAuthStore } from '@/stores/authStore'
import { useWagerDraftStore } from '@/stores/wagerDraftStore'

/** Signs out: the draft (customer and plays) belongs to whoever wrote it, so the next sign-in starts clean. */
export function useSignOut(): () => void {
  const navigate = useNavigate()
  const logout = useAuthStore((state) => state.logout)
  const clearDraft = useWagerDraftStore((state) => state.clearDraft)
  return useCallback(() => {
    clearDraft()
    logout()
    navigate('/login', { replace: true })
  }, [clearDraft, logout, navigate])
}
