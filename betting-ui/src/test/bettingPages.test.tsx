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
import { accountsApi } from '@/api/accountsApi'
import { useAuthStore } from '@/stores/authStore'
import { useWagerDraftStore } from '@/stores/wagerDraftStore'
import type { GameStatus, Wager } from '@/types/betting'
import { LINES, httpError, makeGame, paged, renderAt } from './pageHelpers'

vi.mock('@/api/bettingApi', () => ({
  bettingApi: { getSportTypes: vi.fn(), getGames: vi.fn(), getPendingWagers: vi.fn() },
}))
vi.mock('@/api/accountsApi', () => ({ accountsApi: { getWagerLimits: vi.fn() } }))
const api = vi.mocked(bettingApi)
const accounts = vi.mocked(accountsApi)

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

  it('opens the first sport for a player, whose sports are the tabs', async () => {
    useAuthStore.getState().login('a', 'r', null, 'player01', ['CustomerWeb'], 'Customer', [], 2)
    api.getSportTypes.mockResolvedValue([{ id: 4, name: 'Basketball', code: 'NBA' }, { id: 1, name: 'Football', code: 'NFL' }])
    renderAt(<SportSelectionPage />, { path: '/sports', at: '/sports' })

    await waitFor(() => expect(screen.getByTestId('location')).toHaveTextContent('/sports/4/games'))
    expect(screen.queryByTestId('sport-card')).not.toBeInTheDocument()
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

  /** The board's price buttons, read out in full. */
  function priceLabels(): (string | null)[] {
    return screen.getAllByRole('button', { pressed: false }).concat(screen.queryAllByRole('button', { pressed: true }))
      .filter((b) => b.closest('[data-testid="game-row"]'))
      .map((b) => b.getAttribute('aria-label'))
  }

  it("asks for the sport's games and shows each price in its column, away on top", async () => {
    api.getGames.mockResolvedValue(paged([makeGame()]))
    renderSport('3')

    expect(screen.getByText('Loading games...')).toBeInTheDocument()
    await screen.findByText('#501')
    expect(api.getGames).toHaveBeenCalledWith({ sportTypeId: 3, pageSize: 100 })
    expect(screen.getByRole('heading', { name: 'Football' })).toBeInTheDocument()
    // Home -3: the away side gets the points (+3), the home side gives them (-3).
    expect(priceLabels()).toEqual([
      'Chiefs +3 (-110)', 'Bills -3 (-110)', 'Over 47.5 (-105)', 'Under 47.5 (-115)', 'Chiefs ML +130', 'Bills ML -150',
    ])
    const spread = screen.getByRole('button', { name: 'Chiefs +3 (-110)' })
    expect(spread).toHaveTextContent('+3-110')
  })

  it("shows a player its straight maximums above the board", async () => {
    useAuthStore.getState().login('a', 'r', null, 'player01', ['CustomerWeb'], 'Customer', [], 2)
    accounts.getWagerLimits.mockResolvedValue({
      customerId: 2, maxStraightWager: 500, maxParlayWager: 200, maxParlayPayout: 10_000, maxTeaserWager: 200,
      maxIfBetWager: 500, maxParlayLegs: 6, minimumWager: 5,
    })
    api.getGames.mockResolvedValue(paged([makeGame()]))
    renderSport()

    const max = await screen.findByLabelText('Max wager')
    expect(max).toHaveTextContent('Max wagerSpread$500.00Moneyline$500.00Total$500.00')
    expect(accounts.getWagerLimits).toHaveBeenCalledWith(2)
  })

  it('shows no maximums when the player has no straight limit, nor to staff', async () => {
    useAuthStore.getState().login('a', 'r', null, 'player01', ['CustomerWeb'], 'Customer', [], 2)
    accounts.getWagerLimits.mockResolvedValue({
      customerId: 2, maxStraightWager: 0, maxParlayWager: 0, maxParlayPayout: 0, maxTeaserWager: 0,
      maxIfBetWager: 0, maxParlayLegs: 0, minimumWager: 0,
    })
    api.getGames.mockResolvedValue(paged([makeGame()]))
    renderSport()
    await screen.findByText('#501')
    await waitFor(() => expect(accounts.getWagerLimits).toHaveBeenCalled())
    expect(screen.queryByLabelText('Max wager')).not.toBeInTheDocument()
  })

  it('reads no player limits for staff', async () => {
    useAuthStore.getState().login('t', 'r', 5, 'agent5', ['Agent'], 'Agent')
    api.getGames.mockResolvedValue(paged([makeGame()]))
    renderSport()

    await screen.findByText('#501')
    expect(accounts.getWagerLimits).not.toHaveBeenCalled()
    expect(screen.queryByLabelText('Max wager')).not.toBeInTheDocument()
  })

  it('groups the games by the day they start on, under the column headings', async () => {
    api.getGames.mockResolvedValue(paged([
      makeGame({ id: 1, gameDate: '2026-12-08T18:00:00' }),
      makeGame({ id: 2, homeTeam: 'Jets', awayTeam: 'Bears', gameDate: '2026-12-08T21:00:00' }),
      makeGame({ id: 3, homeTeam: 'Rams', awayTeam: 'Lions', gameDate: '2026-12-10T18:00:00' }),
    ]))
    renderSport()

    const tuesday = await screen.findByRole('region', { name: 'Tuesday, December 8' })
    expect(within(tuesday).getAllByTestId('game-row')).toHaveLength(2)
    expect(within(tuesday).getByText('Spread')).toBeInTheDocument()
    expect(within(tuesday).getByText('6:00 PM')).toBeInTheDocument()
    const thursday = screen.getByRole('region', { name: 'Thursday, December 10' })
    expect(within(thursday).getByText('Lions')).toBeInTheDocument()
  })

  it('gives the home underdog the plus sign and shows a pick-em as PK', async () => {
    api.getGames.mockResolvedValue(paged([
      makeGame({ id: 1, periods: [{ id: 70, periodDescription: 'Game', periodNumber: 0, lines: { ...LINES, spread: 3.5 } }] }),
      makeGame({ id: 2, homeTeam: 'Jets', awayTeam: 'Bears', periods: [{ id: 80, periodDescription: 'Game', periodNumber: 0, lines: { ...LINES, spread: 0 } }] }),
    ]))
    renderSport()

    expect(await screen.findByRole('button', { name: 'Chiefs -3.5 (-110)' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Bills +3.5 (-110)' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Jets PK (-110)' })).toBeInTheDocument()
  })

  it('leaves the price off a teaser-only line', async () => {
    api.getGames.mockResolvedValue(paged([makeGame({
      periods: [{ id: 70, periodDescription: 'Game', periodNumber: 0, lines: { ...LINES, spreadJuice: null, overJuice: null, underJuice: null } }],
    })]))
    renderSport()

    const over = await screen.findByRole('button', { name: 'Over 47.5' })
    expect(over).toHaveTextContent(/^O 47\.5$/)
    expect(screen.getByRole('button', { name: 'Chiefs +3' })).toHaveTextContent(/^\+3$/)
  })

  it('offers only the markets that are open and have a number', async () => {
    api.getGames.mockResolvedValue(paged([makeGame({
      periods: [{
        id: 70, periodDescription: 'Game', periodNumber: 0,
        lines: { ...LINES, spread: null, offeringMoneyLine: false, total: 44 },
      }],
    })]))
    renderSport()

    await screen.findByRole('button', { name: 'Over 44 (-105)' })
    expect(priceLabels()).toEqual(['Over 44 (-105)', 'Under 44 (-115)'])
  })

  it('puts the picked price on the slip, keeps it lit and stays on the board', async () => {
    api.getGames.mockResolvedValue(paged([makeGame()]))
    renderSport()

    const away = await screen.findByRole('button', { name: 'Chiefs +3 (-110)' })
    await userEvent.click(away)

    expect(useWagerDraftStore.getState().items).toEqual([{
      gamePeriodId: 70, homeTeam: 'Bills', awayTeam: 'Chiefs', periodDescription: 'Game', itemType: 'Spread', side: 'Away', line: 3,
    }])
    expect(away).toHaveAttribute('aria-pressed', 'true')
    expect(screen.getByTestId('location')).toHaveTextContent('/sports/1/games')
  })

  it('takes a pick off the slip when its price is clicked again', async () => {
    api.getGames.mockResolvedValue(paged([makeGame()]))
    renderSport()

    const over = await screen.findByRole('button', { name: 'Over 47.5 (-105)' })
    await userEvent.click(over)
    await userEvent.click(over)

    expect(useWagerDraftStore.getState().items).toEqual([])
    expect(over).toHaveAttribute('aria-pressed', 'false')
  })

  it('takes one pick per game period: a second price replaces the first', async () => {
    api.getGames.mockResolvedValue(paged([makeGame()]))
    renderSport()

    await userEvent.click(await screen.findByRole('button', { name: 'Chiefs +3 (-110)' }))
    await userEvent.click(screen.getByRole('button', { name: 'Bills ML -150' }))

    expect(useWagerDraftStore.getState().items).toMatchObject([{ itemType: 'MoneyLine', side: 'Home' }])
    expect(screen.getByRole('button', { name: 'Chiefs +3 (-110)' })).toHaveAttribute('aria-pressed', 'false')
  })

  it.each([
    ['Bills -3 (-110)', 'Spread', 'Home', -3],
    ['Chiefs ML +130', 'MoneyLine', 'Away', 130],
    ['Bills ML -150', 'MoneyLine', 'Home', -150],
    ['Over 47.5 (-105)', 'Total', 'Over', 47.5],
    ['Under 47.5 (-115)', 'Total', 'Under', 47.5],
  ])('picks %s as %s %s at %s', async (label, itemType, side, line) => {
    api.getGames.mockResolvedValue(paged([makeGame()]))
    renderSport()

    await userEvent.click(await screen.findByRole('button', { name: label }))

    expect(useWagerDraftStore.getState().items[0]).toMatchObject({ itemType, side, line })
  })

  it('switches the board between the periods that have lines', async () => {
    api.getGames.mockResolvedValue(paged([makeGame({
      periods: [
        { id: 71, periodDescription: '1st Half', periodNumber: 1, lines: { ...LINES, spread: -1.5, total: 24 } },
        { id: 70, periodDescription: 'Game', periodNumber: 0, lines: LINES },
        { id: 72, periodDescription: '2nd Half', periodNumber: 2, lines: null },
      ],
    })]))
    renderSport()

    const periods = await screen.findByRole('group', { name: 'Period' })
    expect(within(periods).getAllByRole('button').map((b) => b.textContent)).toEqual(['Game', '1st Half'])
    expect(within(periods).getByRole('button', { name: 'Game' })).toHaveAttribute('aria-pressed', 'true')
    expect(screen.getByRole('button', { name: 'Over 47.5 (-105)' })).toBeInTheDocument()

    await userEvent.click(within(periods).getByRole('button', { name: '1st Half' }))
    await userEvent.click(screen.getByRole('button', { name: 'Over 24 (-105)' }))

    expect(useWagerDraftStore.getState().items).toMatchObject([{ gamePeriodId: 71, periodDescription: '1st Half', line: 24 }])
  })

  it('says when a game has no lines for the period, and shows no period choice for one period', async () => {
    api.getGames.mockResolvedValue(paged([
      makeGame({ id: 1, rotationNumber: null, periods: [{ id: 10, periodDescription: 'Game', periodNumber: 0, lines: null }] }),
      makeGame({ id: 2, homeTeam: 'Jets', awayTeam: 'Bears', periods: [
        { id: 20, periodDescription: 'Game', periodNumber: 0, lines: LINES },
        { id: 21, periodDescription: '1st Half', periodNumber: 1, lines: null },
      ] }),
    ]))
    renderSport()

    expect(await screen.findByText('Lines not yet available')).toBeInTheDocument()
    expect(screen.queryByRole('group', { name: 'Period' })).not.toBeInTheDocument()
    expect(priceLabels()).toHaveLength(6)
  })

  it('shows every game without lines when no game has any', async () => {
    api.getGames.mockResolvedValue(paged([makeGame({ periods: [{ id: 10, periodDescription: 'Game', periodNumber: 0, lines: null }] })]))
    renderSport()

    expect(await screen.findByText('Lines not yet available')).toBeInTheDocument()
    expect(screen.getByText('Chiefs')).toBeInTheDocument()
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
