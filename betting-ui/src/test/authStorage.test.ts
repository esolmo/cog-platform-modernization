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

  it('signs out a session saved before a player kept its customer id', async () => {
    sessionStorage.setItem('cog-auth', JSON.stringify({
      state: {
        accessToken: 'old', refreshToken: 'old-r', agentId: null, loginName: 'player01', roles: ['Customer'],
        userType: 'Customer', permissions: [], isAuthenticated: true,
      },
      version: 1,
    }))

    const { useAuthStore } = await import('../stores/authStore')

    expect(useAuthStore.getState()).toMatchObject({ isAuthenticated: false, customerId: null, accessToken: null })
  })

  it("keeps a player's customer id for the session and clears it on sign-out", async () => {
    const { useAuthStore } = await import('../stores/authStore')

    useAuthStore.getState().login('a', 'r', null, 'player01', ['Customer'], 'Customer', [], 42)

    expect(JSON.parse(sessionStorage.getItem('cog-auth') ?? '{}').state.customerId).toBe(42)
    useAuthStore.getState().logout()
    expect(useAuthStore.getState().customerId).toBeNull()
  })
})
