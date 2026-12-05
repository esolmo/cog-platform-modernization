// @vitest-environment jsdom
import { describe, it, expect, beforeEach, vi } from 'vitest'

// Review finding #15: tokens must not be persisted in localStorage.
describe('auth token storage', () => {
  beforeEach(() => {
    localStorage.clear()
    sessionStorage.clear()
    vi.resetModules()
  })

  it('persists tokens to sessionStorage, never localStorage', async () => {
    const { useAuthStore } = await import('../stores/authStore')

    useAuthStore.getState().setTokens('access-abc', 'refresh-xyz')

    expect(sessionStorage.getItem('cog-accounts-auth')).toContain('access-abc')
    expect(localStorage.getItem('cog-accounts-auth')).toBeNull()
  })

  it('removes tokens an older build left in localStorage', async () => {
    localStorage.setItem('cog-accounts-auth', JSON.stringify({ state: { accessToken: 'stale' }, version: 0 }))

    await import('../stores/authStore')

    expect(localStorage.getItem('cog-accounts-auth')).toBeNull()
  })
})
