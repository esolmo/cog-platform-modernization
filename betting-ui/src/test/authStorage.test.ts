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

    expect(sessionStorage.getItem('cog-auth')).toContain('access-abc')
    expect(localStorage.getItem('cog-auth')).toBeNull()
  })

  it('removes tokens an older build left in localStorage', async () => {
    localStorage.setItem('cog-auth', JSON.stringify({ state: { accessToken: 'stale' }, version: 0 }))

    await import('../stores/authStore')

    expect(localStorage.getItem('cog-auth')).toBeNull()
  })

  it('signs out a session saved before user types and permissions were kept', async () => {
    sessionStorage.setItem('cog-auth', JSON.stringify({
      state: { accessToken: 'old', refreshToken: 'old-r', agentId: 7, loginName: 'staff1', roles: ['Supervisor'], isAuthenticated: true },
      version: 0,
    }))

    const { useAuthStore } = await import('../stores/authStore')

    expect(useAuthStore.getState().isAuthenticated).toBe(false)
    expect(useAuthStore.getState().accessToken).toBeNull()
    expect(useAuthStore.getState().agentId).toBeNull()
  })
})
