// @vitest-environment jsdom
import { describe, it, expect, vi, beforeEach } from 'vitest'
import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { SportSelectionPage } from '@/pages/SportSelectionPage'
import { GameSelectionPage } from '@/pages/GameSelectionPage'
import { PendingWagersPage } from '@/pages/PendingWagersPage'
import { GameStatusBadge } from '@/components/admin/GameStatusBadge'
import { MainLayout } from '@/components/layout/MainLayout'
import { bettingApi } from '@/api/bettingApi'
import { useAuthStore } from '@/stores/authStore'
import { useWagerDraftStore } from '@/stores/wagerDraftStore'
import type { GameStatus, Wager } from '@/types/betting'
import { LINES, httpError, makeGame, paged, renderAt } from './pageHelpers'

vi.mock('@/api/bettingApi', () => ({
  bettingApi: { getSportTypes: vi.fn(), getGames: vi.fn(), getPendingWagers: vi.fn() },
}))
const api = vi.mocked(bettingApi)

beforeEach(() => {
  vi.resetAllMocks()
  useAuthStore.getState().logout()
  useWagerDraftStore.getState().clearDraft()
})

describe('SportSelectionPage', () => {
  it('links each sport to its games', async () => {
    api.getSportTypes.mockResolvedValue([{ id: 1, name: 'Football', code: 'NFL' }, { id: 2, name: 'Hockey', code: 'NHL' }])
    renderAt(<SportSelectionPage />)

    expect(screen.getByText('Loading sports...')).toBeInTheDocument()
    const cards = await screen.findAllByTestId('sport-card')
    expect(cards.map((c) => c.getAttribute('href'))).toEqual(['/sports/1/games', '/sports/2/games'])
  })

  it('says so when no sports are open', async () => {
    api.getSportTypes.mockResolvedValue([])
    renderAt(<SportSelectionPage />)

    expect(await screen.findByText('No sports are open for betting.')).toBeInTheDocument()
  })

  it('reports a failed load', async () => {
    api.getSportTypes.mockRejectedValue(httpError(500))
    renderAt(<SportSelectionPage />)

    expect(await screen.findByText('Failed to load sports. Please try again.')).toBeInTheDocument()
  })
})

describe('GameSelectionPage', () => {
  function renderSport(sportId = '1'): void {
    renderAt(<GameSelectionPage />, { path: '/sports/:sportId/games', at: `/sports/${sportId}/games` })
  }

  it('asks for the sport\'s games and lists every line with signed prices', async () => {
    api.getGames.mockResolvedValue(paged([makeGame()]))
    renderSport('3')

    expect(screen.getByText('Loading games...')).toBeInTheDocument()
    await screen.findByText('#501')
    expect(api.getGames).toHaveBeenCalledWith({ sportTypeId: 3, pageSize: 100 })
    const labels = screen.getAllByRole('button').map((b) => b.textContent)
    // Home -3: the away side gets the points (+3.0), the home side gives them (-3.0).
    expect(labels).toEqual(['+3.0 (-110)', '-3.0 (-110)', '+130', '-150', 'O 47.5 (-105)', 'U 47.5 (-115)'])
  })

  it('gives the home underdog the plus sign', async () => {
    api.getGames.mockResolvedValue(paged([makeGame({ periods: [{ id: 70, periodDescription: 'Game', periodNumber: 0, lines: { ...LINES, spread: 3 } }] })]))
    renderSport()

    const spreads = await screen.findAllByTestId('line-button')
    expect(spreads.map((b) => b.textContent)).toEqual(['-3.0 (-110)', '+3.0 (-110)'])
  })

  it('leaves the price off a teaser-only line and shows a pick-em unsigned', async () => {
    api.getGames.mockResolvedValue(paged([makeGame({
      periods: [{ id: 70, periodDescription: 'Game', periodNumber: 0, lines: { ...LINES, spread: 0, spreadJuice: null, overJuice: null, underJuice: null } }],
    })]))
    renderSport()

    expect((await screen.findAllByTestId('line-button')).map((b) => b.textContent)).toEqual(['0.0', '0.0'])
    expect(screen.getByRole('button', { name: 'O 47.5' })).toBeInTheDocument()
  })

  it('offers only the markets that are open and have a number', async () => {
    api.getGames.mockResolvedValue(paged([makeGame({
      periods: [{
        id: 70, periodDescription: 'Game', periodNumber: 0,
        lines: { ...LINES, spread: null, offeringMoneyLine: false, total: 44 },
      }],
    })]))
    renderSport()

    await screen.findByText('O 44 (-105)')
    expect(screen.queryByTestId('line-button')).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: '+130' })).not.toBeInTheDocument()
    expect(screen.getAllByRole('button')).toHaveLength(2)
  })

  it('adds the picked line to the wager slip and opens it', async () => {
    api.getGames.mockResolvedValue(paged([makeGame()]))
    renderSport()

    await userEvent.click(await screen.findByRole('button', { name: '+3.0 (-110)' }))

    expect(useWagerDraftStore.getState().items).toEqual([{
      gamePeriodId: 70, homeTeam: 'Bills', awayTeam: 'Chiefs', periodDescription: 'Game', itemType: 'Spread', side: 'Away', line: 3,
    }])
    expect(screen.getByTestId('location')).toHaveTextContent('/wager/new')
  })

  it.each([
    ['-3.0 (-110)', 'Spread', 'Home', -3],
    ['+130', 'MoneyLine', 'Away', 130],
    ['-150', 'MoneyLine', 'Home', -150],
    ['O 47.5 (-105)', 'Total', 'Over', 47.5],
    ['U 47.5 (-115)', 'Total', 'Under', 47.5],
  ])('picks %s as %s %s at %s', async (label, itemType, side, line) => {
    api.getGames.mockResolvedValue(paged([makeGame()]))
    renderSport()

    await userEvent.click(await screen.findByRole('button', { name: label }))

    expect(useWagerDraftStore.getState().items[0]).toMatchObject({ itemType, side, line })
  })

  it('says when a game has no lines yet, and skips periods without lines', async () => {
    api.getGames.mockResolvedValue(paged([
      makeGame({ id: 1, rotationNumber: null, periods: [{ id: 10, periodDescription: 'Game', periodNumber: 0, lines: null }] }),
      makeGame({ id: 2, homeTeam: 'Jets', awayTeam: 'Bears', periods: [
        { id: 20, periodDescription: 'Game', periodNumber: 0, lines: LINES },
        { id: 21, periodDescription: '1st Half', periodNumber: 1, lines: null },
      ] }),
    ]))
    renderSport()

    expect(await screen.findByText('Lines not yet available')).toBeInTheDocument()
    expect(screen.queryByText('1st Half')).not.toBeInTheDocument()
    expect(screen.getAllByTestId('line-button')).toHaveLength(2)
  })

  it('says when the sport has no games', async () => {
    api.getGames.mockResolvedValue(paged([]))
    renderSport()

    expect(await screen.findByText('No games are scheduled for this sport.')).toBeInTheDocument()
  })

  it('reports a failed load', async () => {
    api.getGames.mockRejectedValue(httpError(503))
    renderSport()

    expect(await screen.findByText('Failed to load games.')).toBeInTheDocument()
  })
})

describe('PendingWagersPage', () => {
  const wager = (id: number, status: Wager['status'], items: Wager['items'] = []): Wager => ({
    id, customerId: 9, customerLoginName: `cust${id}`, placedBy: null, wagerType: 'Straight', status,
    riskAmount: 110, winAmount: 100, actualPayout: null, ticketNumber: null, createdAt: '2026-12-07T15:04:00',
    gradedAt: null, teaser: null, continueOnPush: false, items,
  })

  it('lists an agent\'s own pending wagers with their legs', async () => {
    useAuthStore.getState().login('t', 'r', 5, 'agent5', ['Agent'], 'Agent')
    api.getPendingWagers.mockResolvedValue(paged([wager(1, 'Pending', [{
      id: 11, gamePeriodId: 70, legNumber: 1, homeTeam: 'Bills', awayTeam: 'Chiefs', periodDescription: 'Game',
      itemType: 'MoneyLine', side: 'Home', lineAtTimeOfWager: -150, pointsAtTimeOfWager: null,
      riskAmount: null, winAmount: null, status: 'Pending',
    } as Wager['items'][number]])]))
    renderAt(<PendingWagersPage />)

    expect(screen.getByText('Loading wagers...')).toBeInTheDocument()
    const row = (await screen.findByText('cust1')).closest('tr')!
    expect(api.getPendingWagers).toHaveBeenCalledWith(5)
    expect(within(row).getByText('#1')).toBeInTheDocument()
    expect(within(row).getByText('$110.00')).toBeInTheDocument()
    expect(within(row).getByText('$100.00')).toBeInTheDocument()
    expect(within(row).getByText('12/07 15:04')).toBeInTheDocument()
    expect(within(row).getByText(/Bills/)).toBeInTheDocument()
    expect(screen.queryByLabelText('Agent ID')).not.toBeInTheDocument()
  })

  it.each<Wager['status']>(['Won', 'Lost', 'Push', 'Cancelled', 'NoAction'])('badges a %s wager', async (status) => {
    useAuthStore.getState().login('t', 'r', 5, 'agent5', ['Agent'], 'Agent')
    api.getPendingWagers.mockResolvedValue(paged([wager(2, status)]))
    renderAt(<PendingWagersPage />)

    expect(await screen.findByText(status)).toHaveClass('rounded-full')
  })

  it('says when there are no pending wagers', async () => {
    useAuthStore.getState().login('t', 'r', 5, 'agent5', ['Agent'], 'Agent')
    api.getPendingWagers.mockResolvedValue(paged<Wager>([]))
    renderAt(<PendingWagersPage />)

    expect(await screen.findByText('No pending wagers.')).toBeInTheDocument()
  })

  it('reports a failed load', async () => {
    useAuthStore.getState().login('t', 'r', 5, 'agent5', ['Agent'], 'Agent')
    api.getPendingWagers.mockRejectedValue(httpError(500))
    renderAt(<PendingWagersPage />)

    expect(await screen.findByText('Failed to load wagers.')).toBeInTheDocument()
  })

  it('has an admin pick a valid agent id before loading anything', async () => {
    useAuthStore.getState().login('t', 'r', null, 'admin', ['Admin'], 'Employee')
    api.getPendingWagers.mockResolvedValue(paged([wager(3, 'Pending')]))
    renderAt(<PendingWagersPage />)

    expect(screen.getByText('Enter the agent whose pending wagers to review.')).toBeInTheDocument()
    await userEvent.type(screen.getByLabelText('Agent ID'), '0')
    expect(screen.getByText('Enter the agent whose pending wagers to review.')).toBeInTheDocument()
    await userEvent.clear(screen.getByLabelText('Agent ID'))
    await userEvent.type(screen.getByLabelText('Agent ID'), 'abc')
    expect(api.getPendingWagers).not.toHaveBeenCalled()

    await userEvent.clear(screen.getByLabelText('Agent ID'))
    await userEvent.type(screen.getByLabelText('Agent ID'), ' 12 ')
    expect(await screen.findByText('cust3')).toBeInTheDocument()
    expect(api.getPendingWagers).toHaveBeenLastCalledWith(12)
    expect(screen.getByLabelText('Agent ID')).toHaveValue(' 12 ')
  })

  it('lets staff with Wagers.Read pick the agent too', async () => {
    useAuthStore.getState().login('t', 'r', null, 'auditor', ['Auditor'], 'Employee', ['Wagers.Read'])
    renderAt(<PendingWagersPage />)

    expect(screen.getByLabelText('Agent ID')).toBeInTheDocument()
  })
})

describe('GameStatusBadge', () => {
  it.each<[GameStatus, string]>([
    ['Upcoming', 'Upcoming'], ['InProgress', 'In Progress'], ['Final', 'Final'], ['Postponed', 'Postponed'], ['Cancelled', 'Cancelled'],
  ])('labels %s as "%s"', (status, label) => {
    render(<GameStatusBadge status={status} />)
    expect(screen.getByText(label)).toBeInTheDocument()
  })

  it('shows a status it does not know as it came, in grey', () => {
    render(<GameStatusBadge status={'Suspended' as GameStatus} />)
    expect(screen.getByText('Suspended')).toHaveClass('bg-gray-100')
  })
})

describe('MainLayout', () => {
  function renderLayout(): void {
    render(
      <MemoryRouter initialEntries={['/sports']}>
        <Routes>
          <Route element={<MainLayout />}>
            <Route path="/sports" element={<p>sports page</p>} />
          </Route>
          <Route path="/login" element={<p>login page</p>} />
        </Routes>
      </MemoryRouter>,
    )
  }

  it('shows who is signed in and the page inside the layout', () => {
    useAuthStore.getState().login('t', 'r', 5, 'agent5', ['Agent'], 'Agent')
    renderLayout()

    expect(screen.getByText('agent5')).toBeInTheDocument()
    expect(screen.getByText('sports page')).toBeInTheDocument()
  })

  it('links to the wager slip while it has legs', () => {
    useAuthStore.getState().login('t', 'r', 5, 'agent5', ['Agent'], 'Agent')
    useWagerDraftStore.getState().addItem({ gamePeriodId: 70, homeTeam: 'B', awayTeam: 'C', periodDescription: 'Game', itemType: 'Spread', side: 'Home', line: -3 })
    renderLayout()

    expect(screen.getByRole('link', { name: 'Wager Slip (1)' })).toHaveAttribute('href', '/wager/new')
  })

  it('lists sport types for an admin', () => {
    useAuthStore.getState().login('t', 'r', null, 'admin', ['Admin'], 'Employee')
    renderLayout()

    expect(screen.getByRole('link', { name: 'Sport Types' })).toBeInTheDocument()
  })

  it('signs out, drops the wager draft and goes to the login page', async () => {
    useAuthStore.getState().login('t', 'r', 5, 'agent5', ['Agent'], 'Agent')
    useWagerDraftStore.getState().setCustomer(9, 'cust9')
    useWagerDraftStore.getState().addItem({ gamePeriodId: 70, homeTeam: 'B', awayTeam: 'C', periodDescription: 'Game', itemType: 'Spread', side: 'Home', line: -3 })
    renderLayout()

    await userEvent.click(screen.getByRole('button', { name: 'Sign out' }))

    await waitFor(() => expect(screen.getByText('login page')).toBeInTheDocument())
    expect(useAuthStore.getState().isAuthenticated).toBe(false)
    expect(useWagerDraftStore.getState()).toMatchObject({ customerId: null, items: [] })
  })
})
