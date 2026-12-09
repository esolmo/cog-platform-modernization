// @vitest-environment jsdom
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest'
import { act, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { PlayerLayout } from '@/components/layout/PlayerLayout'
import { bettingApi } from '@/api/bettingApi'
import { accountsApi } from '@/api/accountsApi'
import { useAuthStore } from '@/stores/authStore'
import { useWagerDraftStore, type WagerDraftItem } from '@/stores/wagerDraftStore'
import { LocationProbe, httpError } from './pageHelpers'

vi.mock('@/api/bettingApi', () => ({
  bettingApi: { getSportTypes: vi.fn(), getTeasers: vi.fn(), getCustomerTeasers: vi.fn(), findCustomer: vi.fn() },
}))
vi.mock('@/api/accountsApi', () => ({ accountsApi: { getAccount: vi.fn(), getWagerLimits: vi.fn() } }))
const api = vi.mocked(bettingApi)
const accounts = vi.mocked(accountsApi)

const ACCOUNT = {
  id: 2, loginName: 'player01', status: 'Active',
  balance: {
    creditLimit: 500, wagerLimit: 250, currentBalance: 3, pendingWagerBalance: 20, pendingWagerCount: 2,
    availableCredit: 483, freePlayBalance: 0,
  },
}

const LIMITS = {
  customerId: 2, maxStraightWager: 500, maxParlayWager: 200, maxParlayPayout: 10_000, maxTeaserWager: 150,
  maxIfBetWager: 300, maxParlayLegs: 6, minimumWager: 5,
}

const PICK: WagerDraftItem = {
  gamePeriodId: 70, homeTeam: 'Bills', awayTeam: 'Chiefs', periodDescription: 'Game', itemType: 'Spread', side: 'Away', line: 3,
}

/** A matchMedia that answers `matches` for every query, and lets a test change it. */
function stubScreen(wide: boolean): { resize: (nowWide: boolean) => void } {
  const listeners = new Set<() => void>()
  let matches = wide
  vi.stubGlobal('matchMedia', (query: string) => ({
    get matches() { return matches },
    media: query,
    addEventListener: (_: string, listener: () => void) => listeners.add(listener),
    removeEventListener: (_: string, listener: () => void) => listeners.delete(listener),
  }))
  return {
    resize: (nowWide) => {
      matches = nowWide
      listeners.forEach((listener) => listener())
    },
  }
}

function renderLayout(at: string | { pathname: string; state: unknown } = '/sports/1/games'): void {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <QueryClientProvider client={client}>
      <MemoryRouter initialEntries={[at]}>
        <Routes>
          <Route element={<PlayerLayout />}>
            <Route path="/sports/:sportId/games" element={<p>board</p>} />
            <Route path="/wager/confirm" element={<p>confirm page</p>} />
          </Route>
          <Route path="/login" element={<p>login page</p>} />
        </Routes>
        <LocationProbe />
      </MemoryRouter>
    </QueryClientProvider>,
  )
}

beforeEach(() => {
  vi.resetAllMocks()
  useAuthStore.getState().login('a', 'r', null, 'player01', ['CustomerWeb'], 'Customer', [], 2)
  useWagerDraftStore.getState().clearDraft()
  api.getSportTypes.mockResolvedValue([{ id: 1, name: 'Football', code: 'NFL' }, { id: 2, name: 'Hockey', code: 'NHL' }])
  api.getTeasers.mockResolvedValue([])
  accounts.getAccount.mockResolvedValue(ACCOUNT)
  accounts.getWagerLimits.mockResolvedValue(LIMITS)
})

afterEach(() => vi.unstubAllGlobals())

describe('PlayerLayout', () => {
  it('shows the COG sportsbook bar, the player and the sports as tabs', async () => {
    renderLayout()

    expect(screen.getByText('Sportsbook')).toBeInTheDocument()
    expect(screen.getByText('player01')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'My Bets' })).toHaveAttribute('href', '/bets')
    const tabs = await screen.findByRole('navigation', { name: 'Sports' })
    expect(within(tabs).getAllByRole('link').map((l) => [l.textContent, l.getAttribute('href')])).toEqual([
      ['Football', '/sports/1/games'], ['Hockey', '/sports/2/games'],
    ])
    expect(screen.getByText('board')).toBeInTheDocument()
  })

  it("shows the player's balance, pending and available in the top bar, linking to the account", async () => {
    renderLayout()

    await waitFor(() => expect(screen.getByTestId('summary-balance')).toHaveTextContent('$3.00'))
    expect(screen.getByTestId('summary-pending')).toHaveTextContent('$20.00')
    expect(screen.getByTestId('summary-available')).toHaveTextContent('$483.00')
    expect(accounts.getAccount).toHaveBeenCalledWith(2)
    expect(screen.getByRole('link', { name: 'Account' })).toHaveAttribute('href', '/account')
    expect(screen.getByTestId('summary-balance').closest('a')).toHaveAttribute('href', '/account')
  })

  it('shows dots until the balance arrives, and says when it cannot be read', async () => {
    accounts.getAccount.mockRejectedValue(httpError(503))
    renderLayout()

    expect(screen.getByTestId('summary-balance')).toHaveTextContent('…')
    expect(await screen.findByText('Balance unavailable')).toBeInTheDocument()
  })

  it('shows no sport tabs until there are sports', async () => {
    api.getSportTypes.mockResolvedValue([])
    renderLayout()

    await waitFor(() => expect(api.getSportTypes).toHaveBeenCalled())
    expect(screen.queryByRole('navigation', { name: 'Sports' })).not.toBeInTheDocument()
  })

  it('keeps an empty bet slip beside the board on a wide screen', () => {
    renderLayout()

    const slip = screen.getByRole('region', { name: 'Bet slip' })
    expect(within(slip).getByText('Pick a price on the board to add it to your slip.')).toBeInTheDocument()
    expect(within(slip).queryByRole('button', { name: 'Clear' })).not.toBeInTheDocument()
  })

  it('offers the bet types before any pick, with how each is played and its maximum', async () => {
    renderLayout()

    const slip = screen.getByRole('region', { name: 'Bet slip' })
    expect(within(slip).getAllByRole('radio').map((r) => r.parentElement?.textContent)).toEqual([
      'Straight', 'Parlay', 'Teaser', 'If Bet', 'Reverse', 'Action Reverse',
    ])
    expect(within(slip).getByRole('radio', { name: 'Straight' })).toBeChecked()
    await waitFor(() => expect(within(slip).getByTestId('bet-type-hint')).toHaveTextContent('Each pick is its own bet. Max $500.00 a bet.'))
    expect(accounts.getWagerLimits).toHaveBeenCalledWith(2)

    await userEvent.click(within(slip).getByRole('radio', { name: 'Parlay' }))
    expect(useWagerDraftStore.getState().wagerType).toBe('Parlay')
    expect(within(slip).getByTestId('bet-type-hint')).toHaveTextContent(
      'Pick 2 to 6 plays; every one must win. Max $200.00 a bet. Payout up to $10,000.00.',
    )
    await userEvent.click(within(slip).getByRole('radio', { name: 'Teaser' }))
    expect(within(slip).getByTestId('bet-type-hint')).toHaveTextContent('choose the teaser on the slip. Max $150.00 a bet.')
    expect(within(slip).getByText('Pick a price on the board to add it to your slip.')).toBeInTheDocument()
  })

  it('still says how a bet is played when the limits cannot be read', async () => {
    accounts.getWagerLimits.mockRejectedValue(httpError(503))
    useWagerDraftStore.setState({ wagerType: 'Reverse' })
    renderLayout()

    await waitFor(() => expect(accounts.getWagerLimits).toHaveBeenCalled())
    expect(screen.getByTestId('bet-type-hint')).toHaveTextContent('Pick 2 or more plays; every pair runs both ways as an if-bet.')
    expect(screen.getByTestId('bet-type-hint')).not.toHaveTextContent('Max')
  })

  it('keeps the bet type picked before the plays when the slip opens', async () => {
    renderLayout()
    const slip = screen.getByRole('region', { name: 'Bet slip' })
    await userEvent.click(within(slip).getByRole('radio', { name: 'Parlay' }))

    act(() => {
      useWagerDraftStore.getState().addItem(PICK)
      useWagerDraftStore.getState().addItem({ ...PICK, gamePeriodId: 71 })
    })
    await userEvent.type(within(slip).getByLabelText('Risk Amount ($)'), '20')
    await userEvent.click(within(slip).getByRole('button', { name: 'Review Bet' }))

    await waitFor(() => expect(screen.getByTestId('location')).toHaveTextContent('/wager/confirm'))
    expect(useWagerDraftStore.getState()).toMatchObject({ wagerType: 'Parlay', riskAmount: '20' })
  })

  it('refuses a teaser with a moneyline play, on the slip', async () => {
    useWagerDraftStore.getState().addItem({ ...PICK, itemType: 'MoneyLine', side: 'Away', line: 130 })
    useWagerDraftStore.setState({ wagerType: 'Teaser', teaserId: 4 })
    renderLayout()

    const slip = screen.getByRole('region', { name: 'Bet slip' })
    await userEvent.type(within(slip).getByLabelText('Risk Amount ($)'), '20')
    await userEvent.click(within(slip).getByRole('button', { name: 'Review Bet' }))

    expect(await within(slip).findByText('Only spread and total plays can be teased.')).toBeInTheDocument()
    expect(screen.getByTestId('location')).not.toHaveTextContent('/wager/confirm')
  })

  it('makes each straight pick its own bet, with its own amount', async () => {
    useWagerDraftStore.getState().addItem(PICK)
    useWagerDraftStore.getState().addItem({ ...PICK, gamePeriodId: 71, itemType: 'Total', side: 'Over', line: 47.5 })
    renderLayout()

    const slip = screen.getByRole('region', { name: 'Bet slip' })
    expect(within(slip).queryByLabelText('Risk Amount ($)')).not.toBeInTheDocument()
    await userEvent.type(within(slip).getByLabelText('Risk on Chiefs +3'), '5.25')
    await userEvent.click(within(slip).getByRole('button', { name: 'Review 2 Bets' }))

    // The total is left out: it says what is missing and does not go on.
    expect(await within(slip).findByText('Enter an amount')).toBeInTheDocument()
    expect(screen.getByTestId('location')).not.toHaveTextContent('/wager/confirm')
    expect(within(slip).getByTestId('straight-total')).toHaveTextContent('2 bets, one per pickTotal risk $5.25')

    await userEvent.type(within(slip).getByLabelText('Risk on Over 47.5'), '4')
    expect(within(slip).getByTestId('straight-total')).toHaveTextContent('Total risk $9.25')
    await userEvent.click(within(slip).getByRole('button', { name: 'Review 2 Bets' }))

    await waitFor(() => expect(screen.getByTestId('location')).toHaveTextContent('/wager/confirm'))
    expect(useWagerDraftStore.getState()).toMatchObject({ wagerType: 'Straight', riskAmount: '', stakes: { 70: '5.25', 71: '4' } })
  })

  it('refuses a straight amount over the most one bet may risk', async () => {
    useWagerDraftStore.getState().addItem(PICK)
    renderLayout()

    const slip = screen.getByRole('region', { name: 'Bet slip' })
    await userEvent.type(within(slip).getByLabelText('Risk on Chiefs +3'), '100001')
    await userEvent.click(within(slip).getByRole('button', { name: 'Review Bet' }))

    expect(await within(slip).findByText('Amount exceeds maximum')).toBeInTheDocument()
  })

  it('bets the picks from the slip, with the wager types as tabs and no customer field', async () => {
    useWagerDraftStore.getState().addItem(PICK)
    useWagerDraftStore.getState().addItem({ ...PICK, gamePeriodId: 71, itemType: 'Total', side: 'Over', line: 47.5 })
    renderLayout()

    const slip = screen.getByRole('region', { name: 'Bet slip' })
    expect(within(slip).getByText('2')).toBeInTheDocument()
    expect(within(slip).getByText('Chiefs +3')).toBeInTheDocument()
    expect(within(slip).queryByLabelText('Customer (login or ID)')).not.toBeInTheDocument()
    expect(within(slip).getAllByRole('radio').map((r) => r.parentElement?.textContent)).toEqual([
      'Straight', 'Parlay', 'Teaser', 'If Bet', 'Reverse', 'Action Reverse',
    ])

    await userEvent.click(within(slip).getByRole('radio', { name: 'Parlay' }))
    await userEvent.type(within(slip).getByLabelText('Risk Amount ($)'), '20')
    await userEvent.click(within(slip).getByRole('button', { name: 'Review Bet' }))

    await waitFor(() => expect(screen.getByTestId('location')).toHaveTextContent('/wager/confirm'))
    expect(useWagerDraftStore.getState()).toMatchObject({ customerId: 2, wagerType: 'Parlay', riskAmount: '20' })
    // The confirmation is the slip: no second one beside it.
    expect(screen.queryByRole('region', { name: 'Bet slip' })).not.toBeInTheDocument()
  })

  it('keeps what was chosen when the player comes back to the slip', () => {
    useWagerDraftStore.setState({ items: [PICK, { ...PICK, gamePeriodId: 71 }], wagerType: 'Teaser', riskAmount: '15', teaserId: 4 })
    renderLayout()

    const slip = screen.getByRole('region', { name: 'Bet slip' })
    expect(within(slip).getByRole('radio', { name: 'Teaser' })).toBeChecked()
    expect(within(slip).getByLabelText('Risk Amount ($)')).toHaveValue(15)
  })

  it('removes a pick, or clears the slip', async () => {
    useWagerDraftStore.getState().addItem(PICK)
    useWagerDraftStore.getState().addItem({ ...PICK, gamePeriodId: 71 })
    renderLayout()

    const slip = screen.getByRole('region', { name: 'Bet slip' })
    await userEvent.click(within(slip).getAllByRole('button', { name: 'Remove Chiefs +3' })[0]!)
    expect(useWagerDraftStore.getState().items).toHaveLength(1)

    act(() => useWagerDraftStore.getState().setWagerType('Parlay'))
    await userEvent.click(within(slip).getByRole('button', { name: 'Clear' }))
    expect(useWagerDraftStore.getState().items).toEqual([])
    // The bet type stays: the player clears the picks, not the kind of bet.
    expect(within(slip).getByRole('radio', { name: 'Parlay' })).toBeChecked()
    expect(within(slip).getByText('Pick a price on the board to add it to your slip.')).toBeInTheDocument()
  })

  it('opens the slip as a drawer from the bottom bar on a phone', async () => {
    stubScreen(false)
    useWagerDraftStore.getState().addItem(PICK)
    renderLayout()

    expect(screen.queryByRole('region', { name: 'Bet slip' })).not.toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: /Bet Slip/ }))

    const drawer = screen.getByRole('dialog', { name: 'Bet slip' })
    expect(within(drawer).getByText('Chiefs +3')).toBeInTheDocument()
    expect(within(drawer).getByRole('button', { name: 'Close bet slip' })).toHaveFocus()
    await userEvent.click(within(drawer).getByRole('button', { name: 'Close bet slip' }))
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
  })

  it('closes the drawer on Escape', async () => {
    stubScreen(false)
    renderLayout()

    await userEvent.click(screen.getByRole('button', { name: /Bet Slip/ }))
    expect(screen.getByRole('dialog', { name: 'Bet slip' })).toBeInTheDocument()
    await userEvent.keyboard('{Shift}')
    expect(screen.getByRole('dialog', { name: 'Bet slip' })).toBeInTheDocument()
    await userEvent.keyboard('{Escape}')

    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
  })

  it('closes the drawer when the player goes on to the confirmation', async () => {
    stubScreen(false)
    useWagerDraftStore.getState().addItem(PICK)
    renderLayout()

    await userEvent.click(screen.getByRole('button', { name: /Bet Slip/ }))
    const drawer = screen.getByRole('dialog', { name: 'Bet slip' })
    await userEvent.type(within(drawer).getByLabelText('Risk on Chiefs +3'), '10')
    await userEvent.click(within(drawer).getByRole('button', { name: 'Review Bet' }))

    expect(await screen.findByText('confirm page')).toBeInTheDocument()
    // One straight is confirmed the usual way, with its amount as the wager's.
    expect(useWagerDraftStore.getState().riskAmount).toBe('10')
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /Bet Slip/ })).not.toBeInTheDocument()
  })

  it('moves the slip between the drawer and the side when the screen is resized', () => {
    const screenSize = stubScreen(false)
    renderLayout()
    expect(screen.queryByRole('region', { name: 'Bet slip' })).not.toBeInTheDocument()

    act(() => screenSize.resize(true))

    expect(screen.getByRole('region', { name: 'Bet slip' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /Bet Slip/ })).not.toBeInTheDocument()
  })

  it('says when a bet was just placed', () => {
    renderLayout({ pathname: '/sports/1/games', state: { placedWagerId: 55 } })

    expect(screen.getByRole('status')).toHaveTextContent('Bet #55 placed. See your open bets')
    expect(screen.getByRole('link', { name: 'See your open bets' })).toHaveAttribute('href', '/bets')
  })

  it('says when several bets were just placed', () => {
    renderLayout({ pathname: '/sports/1/games', state: { placedWagerIds: [55, 56, 57] } })

    expect(screen.getByRole('status')).toHaveTextContent('3 bets placed: #55, #56, #57. See your open bets')
  })

  it('signs the player out and drops the slip', async () => {
    useWagerDraftStore.getState().addItem(PICK)
    renderLayout()

    await userEvent.click(screen.getByRole('button', { name: 'Sign out' }))

    expect(await screen.findByText('login page')).toBeInTheDocument()
    expect(useAuthStore.getState().isAuthenticated).toBe(false)
    expect(useWagerDraftStore.getState().items).toEqual([])
  })
})
