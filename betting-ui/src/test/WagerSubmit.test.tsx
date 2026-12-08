// @vitest-environment jsdom
import { describe, it, expect, vi, beforeEach } from 'vitest'
import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom'
import { WagerConfirmationPage } from '@/pages/WagerConfirmationPage'
import { bettingApi } from '@/api/bettingApi'
import { useWagerDraftStore } from '@/stores/wagerDraftStore'
import { useAuthStore } from '@/stores/authStore'
import type { Wager, WagerQuote } from '@/types/betting'
import { httpError } from './pageHelpers'

vi.mock('@/api/bettingApi', () => ({
  bettingApi: { quoteWager: vi.fn(), createWager: vi.fn() },
}))
const api = vi.mocked(bettingApi)

const QUOTE: WagerQuote = {
  customerId: 1, wagerType: 'Straight', riskAmount: 150, winAmount: 100, teaser: null, continueOnPush: false,
  items: [{ gamePeriodId: 7, itemType: 'MoneyLine', side: 'Home', lineAtTimeOfWager: -150, pointsAtTimeOfWager: null, riskAmount: null, winAmount: null }],
}

function PendingProbe(): React.ReactElement {
  const location = useLocation()
  return <p>pending:{String((location.state as { newWagerId?: number } | null)?.newWagerId)}</p>
}

function SportsProbe(): React.ReactElement {
  const location = useLocation()
  return <p>sports:{String((location.state as { placedWagerId?: number } | null)?.placedWagerId)}</p>
}

function renderConfirm(): QueryClient {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false }, mutations: { retry: false } } })
  render(
    <QueryClientProvider client={client}>
      <MemoryRouter initialEntries={['/wager/new', '/wager/confirm']} initialIndex={1}>
        <Routes>
          <Route path="/wager/confirm" element={<WagerConfirmationPage />} />
          <Route path="/wager/new" element={<p>wager entry</p>} />
          <Route path="/wagers/pending" element={<PendingProbe />} />
          <Route path="/sports" element={<SportsProbe />} />
        </Routes>
      </MemoryRouter>
    </QueryClientProvider>,
  )
  return client
}

beforeEach(() => {
  vi.resetAllMocks()
  useAuthStore.getState().logout()
  api.quoteWager.mockResolvedValue(QUOTE)
  useWagerDraftStore.getState().clearDraft()
  useWagerDraftStore.getState().setCustomer(1, 'cust1')
  useWagerDraftStore.getState().setRiskAmount('150')
  useWagerDraftStore.getState().addItem({
    gamePeriodId: 7, homeTeam: 'Team A', awayTeam: 'Team B', periodDescription: 'Full Game', itemType: 'MoneyLine', side: 'Home', line: -150,
  })
})

describe('WagerConfirmationPage submit', () => {
  it('places a player\'s bet and takes it back to the board, which says so', async () => {
    useAuthStore.getState().login('a', 'r', null, 'player01', ['CustomerWeb'], 'Customer', [], 1)
    api.createWager.mockResolvedValue({ id: 55 } as Wager)
    const client = renderConfirm()
    client.setQueryData(['playerAccount', 1], { id: 1 })
    client.setQueryData(['myBets', 1, 'open'], { items: [] })

    expect(await screen.findByRole('heading', { name: 'Confirm Bet' })).toBeInTheDocument()
    expect(screen.getByText('Account')).toBeInTheDocument()
    expect(screen.getByText('These are your prices: placing the bet checks them again.')).toBeInTheDocument()
    await userEvent.click(await screen.findByRole('button', { name: 'Place Bet' }))

    expect(await screen.findByText('sports:55')).toBeInTheDocument()
    // The bet moved the balance and joined the open bets: both are read again.
    expect(client.getQueryState(['playerAccount', 1])?.isInvalidated).toBe(true)
    expect(client.getQueryState(['myBets', 1, 'open'])?.isInvalidated).toBe(true)
    expect(useWagerDraftStore.getState().items).toEqual([])
  })

  it('places the wager once, shows it in the pending list and clears the draft', async () => {
    api.createWager.mockResolvedValue({ id: 321 } as Wager)
    renderConfirm()

    await userEvent.click(await screen.findByRole('button', { name: 'Submit Wager' }))

    expect(await screen.findByText('pending:321')).toBeInTheDocument()
    expect(api.createWager).toHaveBeenCalledTimes(1)
    expect(api.createWager.mock.calls[0][0]).toMatchObject({
      customerId: 1, wagerType: 'Straight', riskAmount: 150,
      items: [{ gamePeriodId: 7, itemType: 'MoneyLine', side: 'Home' }],
      idempotencyKey: expect.stringMatching(/^[0-9a-f-]{36}$/),
    })
    expect(useWagerDraftStore.getState().items).toEqual([])
  })

  it('retries a failed submit with the same idempotency key, so it cannot be placed twice', async () => {
    api.createWager.mockRejectedValueOnce(httpError(503)).mockResolvedValueOnce({ id: 9 } as Wager)
    renderConfirm()

    await userEvent.click(await screen.findByRole('button', { name: 'Submit Wager' }))
    expect(await screen.findByText('Failed to submit wager. Please try again.')).toBeInTheDocument()
    expect(useWagerDraftStore.getState().items).toHaveLength(1)

    await userEvent.click(screen.getByRole('button', { name: 'Submit Wager' }))
    expect(await screen.findByText('pending:9')).toBeInTheDocument()
    const [first, second] = api.createWager.mock.calls.map((c) => c[0].idempotencyKey)
    expect(second).toBe(first)
  })

  it('disables both buttons while the wager is being placed', async () => {
    let finish: (w: Wager) => void = () => {}
    api.createWager.mockReturnValue(new Promise((resolve) => { finish = resolve }))
    renderConfirm()

    await userEvent.click(await screen.findByRole('button', { name: 'Submit Wager' }))

    expect(screen.getByRole('button', { name: 'Submitting...' })).toBeDisabled()
    expect(screen.getByRole('button', { name: 'Back' })).toBeDisabled()
    finish({ id: 1 } as Wager)
    expect(await screen.findByText('pending:1')).toBeInTheDocument()
  })

  it('goes back to the wager entry', async () => {
    renderConfirm()

    await userEvent.click(await screen.findByRole('button', { name: 'Back' }))

    expect(screen.getByText('wager entry')).toBeInTheDocument()
  })

  it.each([
    ['no customer', () => useWagerDraftStore.setState({ customerId: null })],
    ['no legs', () => useWagerDraftStore.setState({ items: [] })],
  ])('sends a draft with %s back to the sports without pricing it', async (_case, empty) => {
    empty()
    renderConfirm()

    expect(await screen.findByText('sports:undefined')).toBeInTheDocument()
    expect(api.quoteWager).not.toHaveBeenCalled()
  })
})
