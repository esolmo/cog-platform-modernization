'use strict'

import { describe, it, expect, vi, beforeEach } from 'vitest'
import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router-dom'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { casinoApi } from '@/api/casinoApi'
import App from '@/App'
import { useAuthStore } from '@/stores/authStore'

beforeEach(() => {
  vi.restoreAllMocks()
  useAuthStore.getState().logout()
})

// ─── routes and layout ───────────────────────────────────────────────────────

function renderApp(path: string) {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  return render(
    <QueryClientProvider client={qc}>
      <MemoryRouter initialEntries={[path]}>
        <App />
      </MemoryRouter>
    </QueryClientProvider>
  )
}

describe('App routes', () => {
  it.each(['/casino', '/setup', '/'])('sends an anonymous visitor from %s to the login page', (path) => {
    renderApp(path)
    expect(screen.getByLabelText(/username/i)).toBeInTheDocument()
  })

  it('opens the lobby from / and from an unknown path once signed in', async () => {
    useAuthStore.getState().setAuth('tok', 'player01', '1001')
    vi.spyOn(casinoApi, 'getSession').mockReturnValue(new Promise(() => {})) // stays loading
    renderApp('/nowhere')
    expect(await screen.findByRole('heading', { name: 'Live Dealer Casino' })).toBeInTheDocument()
  })

  it('opens setup inside the layout', () => {
    useAuthStore.getState().setAuth('tok', 'player01', '1001')
    renderApp('/setup')
    expect(screen.getByRole('heading', { name: 'Welcome to COG Live Dealer' })).toBeInTheDocument()
    expect(screen.getByText('player01')).toBeInTheDocument()
  })
})

describe('MainLayout', () => {
  it('highlights the current section', () => {
    useAuthStore.getState().setAuth('tok', 'player01', '1001')
    renderApp('/setup')
    expect(screen.getByRole('link', { name: 'Setup' })).toHaveClass('bg-yellow-600')
    expect(screen.getByRole('link', { name: '♠ Live Dealer' })).not.toHaveClass('bg-yellow-600')
  })

  it('signs out and returns to the login page', async () => {
    useAuthStore.getState().setAuth('tok', 'player01', '1001')
    renderApp('/setup')
    await userEvent.click(screen.getByRole('button', { name: 'Sign out' }))
    await waitFor(() => expect(screen.getByLabelText(/username/i)).toBeInTheDocument())
    expect(useAuthStore.getState()).toMatchObject({ accessToken: null, loginName: null, customerId: null })
  })

  it('hides the login name when there is none', () => {
    useAuthStore.setState({ accessToken: 'tok', loginName: null, customerId: null })
    renderApp('/setup')
    expect(screen.queryByText('player01')).not.toBeInTheDocument()
  })
})

