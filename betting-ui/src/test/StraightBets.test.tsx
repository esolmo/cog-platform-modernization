// @vitest-environment jsdom
import { describe, it, expect, vi, beforeEach } from 'vitest'
import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom'
import { WagerConfirmationPage } from '@/pages/WagerConfirmationPage'
import { bettingApi } from '@/api/bettingApi'
import { useWagerDraftStore, type WagerDraftItem } from '@/stores/wagerDraftStore'
import { useAuthStore } from '@/stores/authStore'
import type { CreateWagerRequest, Wager, WagerQuote } from '@/types/betting'
import { httpError } from './pageHelpers'

vi.mock('@/api/bettingApi', () => ({
  bettingApi: { quoteWager: vi.fn(), createWager: vi.fn() },
}))
const api = vi.mocked(bettingApi)

const BILLS: WagerDraftItem = {
  gamePeriodId: 301, homeTeam: 'Bills', awayTeam: 'Dolphins', periodDescription: 'Game', itemType: 'Spread', side: 'Home', line: -3,
}
const DOLPHINS_ML: WagerDraftItem = {
  gamePeriodId: 302, homeTeam: 'Jets', awayTeam: 'Dolphins', periodDescription: 'Game', itemType: 'MoneyLine', side: 'Away', line: 140,
}
const LIONS_ML: WagerDraftItem = {
  gamePeriodId: 303, homeTeam: 'Lions', awayTeam: 'Bears', periodDescription: 'Game', itemType: 'MoneyLine', side: 'Home', line: -280,
}

/** What the server quotes for one straight: the leg at the customer's price and its win. */
function quoteFor(request: CreateWagerRequest): WagerQuote {
  const leg = request.items[0]!
  const price = { 301: -110, 302: 140, 303: -280 }[leg.gamePeriodId] ?? -110
  const win = price > 0 ? (request.riskAmount * price) / 100 : (request.riskAmount * 100) / -price
  return {
    customerId: request.customerId, wagerType: 'Straight', riskAmount: request.riskAmount, winAmount: Math.round(win * 100) / 100,
    teaser: null, continueOnPush: false,
    items: [{ ...leg, lineAtTimeOfWager: price, pointsAtTimeOfWager: leg.itemType === 'Spread' ? -3 : null, riskAmount: null, winAmount: null }],
  }
}

function PlacedProbe(): React.ReactElement {
  const location = useLocation()
  const state = location.state as { placedWagerIds?: number[]; newWagerId?: number } | null
  return <p>{location.pathname}:{JSON.stringify(state)}</p>
}

function renderConfirm(): QueryClient {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false }, mutations: { retry: false } } })
  render(
    <QueryClientProvider client={client}>
      <MemoryRouter initialEntries={['/sports/1/games', '/wager/confirm']} initialIndex={1}>
        <Routes>
          <Route path="/wager/confirm" element={<WagerConfirmationPage />} />
          <Route path="/sports/1/games" element={<p>board</p>} />
          <Route path="/sports" element={<PlacedProbe />} />
          <Route path="/wagers/pending" element={<PlacedProbe />} />
        </Routes>
      </MemoryRouter>
    </QueryClientProvider>,
  )
  return client
}

/** Three straights on the slip as the slip leaves them: an amount per pick and no single amount. */
function draftThreeStraights(): void {
  const draft = useWagerDraftStore.getState()
  draft.setCustomer(1003, 'DEMO101')
  for (const item of [BILLS, DOLPHINS_ML, LIONS_ML]) draft.addItem(item)
  draft.setStake(301, '5.50')
  draft.setStake(302, '4')
  draft.setStake(303, '19.60')
}

beforeEach(() => {
  vi.resetAllMocks()
  useAuthStore.getState().login('a', 'r', null, 'DEMO101', ['CustomerWeb'], 'Customer', [], 1003)
  useWagerDraftStore.getState().clearDraft()
  api.quoteWager.mockImplementation(async (request) => quoteFor(request))
  draftThreeStraights()
})

describe('several straight bets', () => {
  it('quotes each pick as its own straight and shows each risk and win, with the totals', async () => {
    renderConfirm()

    expect(screen.getByRole('heading', { name: 'Confirm 3 Bets' })).toBeInTheDocument()
    await waitFor(() => expect(screen.getByTestId('total-win')).toHaveTextContent('$17.60'))
    expect(api.quoteWager).toHaveBeenCalledTimes(3)
    expect(api.quoteWager).toHaveBeenCalledWith({
      customerId: 1003, wagerType: 'Straight', riskAmount: 5.5, items: [{ gamePeriodId: 301, itemType: 'Spread', side: 'Home' }],
    })
    const rows = screen.getAllByTestId('straight-bet')
    expect(rows.map((row) => within(row).getAllByRole('cell').slice(1).map((cell) => cell.textContent))).toEqual([
      ['$5.50', '$5.00'], ['$4.00', '$5.60'], ['$19.60', '$7.00'],
    ])
    expect(screen.getByTestId('total-risk')).toHaveTextContent('$29.10')
  })

  it('places every bet with its own idempotency key, then tells the board all of them', async () => {
    let nextId = 55
    api.createWager.mockImplementation(async () => ({ id: nextId++ }) as Wager)
    const client = renderConfirm()
    client.setQueryData(['playerAccount', 1003], { id: 1003 })

    await userEvent.click(await screen.findByRole('button', { name: 'Place 3 Bets' }))

    expect(await screen.findByText('/sports:{"placedWagerIds":[55,56,57]}')).toBeInTheDocument()
    const sent = api.createWager.mock.calls.map(([request]) => request)
    expect(sent.map((request) => [request.items[0]?.gamePeriodId, request.riskAmount])).toEqual([[301, 5.5], [302, 4], [303, 19.6]])
    expect(new Set(sent.map((request) => request.idempotencyKey)).size).toBe(3)
    expect(client.getQueryState(['playerAccount', 1003])?.isInvalidated).toBe(true)
    expect(useWagerDraftStore.getState().items).toEqual([])
  })

  it('takes staff to the pending wagers with the last one placed', async () => {
    useAuthStore.getState().login('t', 'r', 5, 'agent5', ['Agent'], 'Agent')
    let nextId = 70
    api.createWager.mockImplementation(async () => ({ id: nextId++ }) as Wager)
    renderConfirm()

    expect(screen.getByRole('heading', { name: 'Confirm 3 Wagers' })).toBeInTheDocument()
    expect(screen.getByText('Customer')).toBeInTheDocument()
    await userEvent.click(await screen.findByRole('button', { name: 'Place 3 Wagers' }))

    expect(await screen.findByText('/wagers/pending:{"newWagerId":72}')).toBeInTheDocument()
  })

  it('stops at a refused bet: the placed ones leave the slip and a retry places only the rest, with the same key', async () => {
    api.createWager
      .mockResolvedValueOnce({ id: 55 } as Wager)
      .mockRejectedValueOnce(httpError(422, { title: 'Wager amount exceeds limit of 3' }))
    renderConfirm()

    await userEvent.click(await screen.findByRole('button', { name: 'Place 3 Bets' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('Dolphins ML +140 was not placed: Wager amount exceeds limit of 3')
    expect(screen.getByRole('status')).toHaveTextContent('Placed bet #55.')
    expect(useWagerDraftStore.getState().items.map((item) => item.gamePeriodId)).toEqual([302, 303])
    expect(useWagerDraftStore.getState().stakes).toEqual({ 302: '4', 303: '19.60' })
    const refusedKey = api.createWager.mock.calls[1]?.[0].idempotencyKey

    api.createWager.mockResolvedValueOnce({ id: 56 } as Wager).mockResolvedValueOnce({ id: 57 } as Wager)
    await userEvent.click(await screen.findByRole('button', { name: 'Place 2 Bets' }))

    expect(await screen.findByText('/sports:{"placedWagerIds":[55,56,57]}')).toBeInTheDocument()
    expect(api.createWager.mock.calls[2]?.[0]).toMatchObject({ items: [{ gamePeriodId: 302 }], idempotencyKey: refusedKey })
  })

  it('stays on the bets when only one is left after a refusal', async () => {
    api.createWager
      .mockResolvedValueOnce({ id: 55 } as Wager)
      .mockResolvedValueOnce({ id: 56 } as Wager)
      .mockRejectedValueOnce(new Error('network'))
    renderConfirm()

    await userEvent.click(await screen.findByRole('button', { name: 'Place 3 Bets' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('Lions ML -280 was not placed: It could not be placed.')
    expect(screen.getByRole('status')).toHaveTextContent('Placed bets #55, #56.')
    expect(screen.getByRole('button', { name: 'Place 1 Bet' })).toBeEnabled()
  })

  it('cannot be placed while a bet cannot be priced, and says which', async () => {
    api.quoteWager.mockImplementation(async (request) => {
      if (request.items[0]?.gamePeriodId === 302) throw httpError(400, { title: 'The line is off the board' })
      return quoteFor(request)
    })
    renderConfirm()

    expect(await screen.findByText('The line is off the board')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Place 3 Bets' })).toBeDisabled()
    expect(screen.getByTestId('total-win')).toHaveTextContent('…')
  })

  it('goes back to the slip without placing anything', async () => {
    renderConfirm()

    await userEvent.click(screen.getByRole('button', { name: 'Back' }))

    expect(screen.getByText('board')).toBeInTheDocument()
    expect(api.createWager).not.toHaveBeenCalled()
  })

  it('confirms a single straight the usual way', async () => {
    useWagerDraftStore.getState().clearDraft()
    useWagerDraftStore.getState().setCustomer(1003, 'DEMO101')
    useWagerDraftStore.getState().addItem(BILLS)
    useWagerDraftStore.getState().setRiskAmount('5.50')
    renderConfirm()

    expect(screen.getByRole('heading', { name: 'Confirm Bet' })).toBeInTheDocument()
    expect(await screen.findByRole('button', { name: 'Place Bet' })).toBeInTheDocument()
  })

  it('goes back to the games when the slip is empty', async () => {
    useAuthStore.getState().logout()
    useWagerDraftStore.setState({ customerId: null })
    renderConfirm()

    expect(await screen.findByText(/^\/sports:/)).toBeInTheDocument()
  })
})
