// @vitest-environment jsdom
import { describe, it, expect, vi, beforeEach } from 'vitest'
import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import App from '@/App'
import { LoginPage } from '@/pages/LoginPage'
import { apiClient } from '@/api/client'
import { useAuthStore } from '@/stores/authStore'
import { httpError, renderAt } from './pageHelpers'

vi.mock('@/api/client', () => ({ apiClient: { post: vi.fn() } }))

// The routes are under test here, not the pages: each page is a stub that names itself.
vi.mock('@/pages/SportSelectionPage', () => ({ SportSelectionPage: () => <p>page:sports</p> }))
vi.mock('@/pages/GameSelectionPage', () => ({ GameSelectionPage: () => <p>page:games</p> }))
vi.mock('@/pages/WagerEntryPage', () => ({ WagerEntryPage: () => <p>page:wager-new</p> }))
vi.mock('@/pages/WagerConfirmationPage', () => ({ WagerConfirmationPage: () => <p>page:wager-confirm</p> }))
vi.mock('@/pages/PendingWagersPage', () => ({ PendingWagersPage: () => <p>page:pending</p> }))
vi.mock('@/pages/ShadesPage', () => ({ ShadesPage: () => <p>page:shades</p> }))
vi.mock('@/pages/admin/GamesManagerPage', () => ({ GamesManagerPage: () => <p>page:admin-games</p> }))
vi.mock('@/pages/admin/GameDetailPage', () => ({ GameDetailPage: () => <p>page:admin-game</p> }))
vi.mock('@/pages/admin/SportsManagerPage', () => ({ SportsManagerPage: () => <p>page:admin-sports</p> }))

const post = vi.mocked(apiClient.post)

const LOGIN = {
  accessToken: 'a', refreshToken: 'r', userId: 1, domainEntityId: 5, loginName: 'agent5',
  roles: ['Agent'], userType: 'Agent', permissions: ['Wagers.Read'],
}

beforeEach(() => {
  vi.resetAllMocks()
  useAuthStore.getState().logout()
})

describe('LoginPage', () => {
  async function signIn(loginName = 'agent5', password = 'secret'): Promise<void> {
    renderAt(<LoginPage />, { path: '/login', at: '/login' })
    await userEvent.type(screen.getByLabelText('Username'), loginName)
    await userEvent.type(screen.getByLabelText('Password'), password)
    await userEvent.click(screen.getByRole('button', { name: 'Sign In' }))
  }

  it('signs an agent in with its agent id and goes to the sports', async () => {
    post.mockResolvedValue({ data: LOGIN })
    await signIn()

    await waitFor(() => expect(screen.getByTestId('location')).toHaveTextContent('/sports'))
    expect(post).toHaveBeenCalledWith('/auth/login', { loginName: 'agent5', password: 'secret' })
    expect(useAuthStore.getState()).toMatchObject({
      isAuthenticated: true, agentId: 5, loginName: 'agent5', userType: 'Agent', permissions: ['Wagers.Read'],
    })
  })

  it('gives staff no agent id, even when the login has a domain id', async () => {
    post.mockResolvedValue({ data: { ...LOGIN, userType: 'Employee', domainEntityId: 77, permissions: undefined } })
    await signIn()

    await waitFor(() => expect(useAuthStore.getState().isAuthenticated).toBe(true))
    expect(useAuthStore.getState()).toMatchObject({ agentId: null, customerId: null, permissions: [] })
  })

  it("keeps a player's domain id as its customer id, not an agent id", async () => {
    post.mockResolvedValue({
      data: { ...LOGIN, userType: 'Customer', domainEntityId: 42, loginName: 'player01', roles: ['Customer'], permissions: [] },
    })
    await signIn('player01')

    await waitFor(() => expect(useAuthStore.getState().isAuthenticated).toBe(true))
    expect(useAuthStore.getState()).toMatchObject({ agentId: null, customerId: 42, loginName: 'player01', userType: 'Customer' })
  })

  it('gives an agent no customer id', async () => {
    post.mockResolvedValue({ data: LOGIN })
    await signIn()

    await waitFor(() => expect(useAuthStore.getState().isAuthenticated).toBe(true))
    expect(useAuthStore.getState()).toMatchObject({ agentId: 5, customerId: null })
  })

  it('requires both fields before sending anything', async () => {
    renderAt(<LoginPage />, { path: '/login', at: '/login' })
    await userEvent.click(screen.getByRole('button', { name: 'Sign In' }))

    expect(await screen.findByText('Username is required')).toBeInTheDocument()
    expect(screen.getByText('Password is required')).toBeInTheDocument()
    expect(post).not.toHaveBeenCalled()
  })

  it('says the credentials were wrong on a 401', async () => {
    post.mockRejectedValue(httpError(401, { title: 'Authentication failed' }))
    await signIn()

    expect(await screen.findByRole('alert')).toHaveTextContent('Invalid credentials. Please try again.')
    expect(useAuthStore.getState().isAuthenticated).toBe(false)
  })

  it.each([
    ['a server error', httpError(500)],
    ['a network failure', new Error('Network Error')],
  ])('does not blame the credentials for %s', async (_case, error) => {
    post.mockRejectedValue(error)
    await signIn()

    expect(await screen.findByRole('alert')).toHaveTextContent('Could not sign in right now. Please try again.')
  })

  it('shows progress while signing in', async () => {
    let finish: (value: unknown) => void = () => {}
    post.mockReturnValue(new Promise((resolve) => { finish = resolve }))
    await signIn()

    expect(screen.getByRole('button', { name: 'Signing in...' })).toBeDisabled()
    finish({ data: LOGIN })
    await waitFor(() => expect(screen.getByTestId('location')).toHaveTextContent('/sports'))
  })
})

describe('App routes', () => {
  function renderApp(path: string): void {
    window.history.pushState({}, '', path)
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
    render(<QueryClientProvider client={client}><App /></QueryClientProvider>)
  }

  it('sends a signed-out user to the login page', async () => {
    renderApp('/admin/games')

    expect(await screen.findByRole('heading', { name: 'COG Betting' })).toBeInTheDocument()
    expect(window.location.pathname).toBe('/login')
  })

  it('opens the sports for a signed-in user at the root', async () => {
    useAuthStore.getState().login('a', 'r', 5, 'agent5', ['Agent'], 'Agent')
    renderApp('/')

    expect(await screen.findByText('page:sports')).toBeInTheDocument()
    expect(window.location.pathname).toBe('/sports')
    expect(screen.getByRole('button', { name: 'Sign out' })).toBeInTheDocument()
  })

  it.each([
    ['/sports/3/games', 'page:games'],
    ['/wager/new', 'page:wager-new'],
    ['/wager/confirm', 'page:wager-confirm'],
    ['/wagers/pending', 'page:pending'],
    ['/shades', 'page:shades'],
    ['/admin/games', 'page:admin-games'],
    ['/admin/games/7', 'page:admin-game'],
    ['/admin/sports', 'page:admin-sports'],
  ])('routes %s inside the layout', async (path, page) => {
    useAuthStore.getState().login('a', 'r', null, 'admin', ['Admin'], 'Employee')
    renderApp(path)

    expect(await screen.findByText(page)).toBeInTheDocument()
  })
})
