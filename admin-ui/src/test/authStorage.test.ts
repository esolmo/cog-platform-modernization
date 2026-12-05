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
    const { useAuthStore } = await import('../store/authStore')

    useAuthStore.getState().setTokens('access-abc', 'refresh-xyz')

    expect(sessionStorage.getItem('admin-auth')).toContain('access-abc')
    expect(localStorage.getItem('admin-auth')).toBeNull()
  })

  it('removes tokens an older build left in localStorage', async () => {
    localStorage.setItem('admin-auth', JSON.stringify({ state: { accessToken: 'stale' }, version: 0 }))

    await import('../store/authStore')

    expect(localStorage.getItem('admin-auth')).toBeNull()
  })
})
