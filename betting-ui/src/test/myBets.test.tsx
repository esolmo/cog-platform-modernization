// @vitest-environment jsdom
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest'
import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MyBetsPage } from '@/pages/MyBetsPage'
import { WagerTicket } from '@/components/bets/WagerTicket'
import { bettingApi } from '@/api/bettingApi'
import { money, signedMoney } from '@/lib/money'
import { wagerNet } from '@/lib/wagerTypes'
import { useAuthStore } from '@/stores/authStore'
import type { Wager, WagerItem } from '@/types/betting'
import { httpError, paged, renderAt } from './pageHelpers'

vi.mock('@/api/bettingApi', () => ({ bettingApi: { getWagersByCustomer: vi.fn() } }))
const api = vi.mocked(bettingApi)

/** Wednesday, December 9 2026, noon local time: this week runs Monday Dec 7 to Sunday Dec 13. */
const NOW = new Date(2026, 11, 9, 12, 0, 0)

function leg(overrides: Partial<WagerItem> = {}): WagerItem {
  return {
    id: 1, gamePeriodId: 70, legNumber: 1, homeTeam: 'Bills', awayTeam: 'Chiefs', periodDescription: 'Game',
    itemType: 'Spread', side: 'Away', lineAtTimeOfWager: -110, pointsAtTimeOfWager: -3, riskAmount: null, winAmount: null,
    status: 'Pending', ...overrides,
  }
}

function wager(overrides: Partial<Wager> = {}): Wager {
  return {
    id: 11, customerId: 2, customerLoginName: 'player01', placedBy: 'player01', wagerType: 'Straight', status: 'Pending',
    riskAmount: 110, winAmount: 100, actualPayout: null, ticketNumber: null,
    createdAt: new Date(2026, 11, 8, 18, 30).toISOString(), gradedAt: null, teaser: null, continueOnPush: false,
    items: [leg()], ...overrides,
  }
}

function renderBets(at = '/bets'): void {
  renderAt(<MyBetsPage />, { path: '/bets', at })
}

beforeEach(() => {
  vi.resetAllMocks()
  vi.useFakeTimers({ toFake: ['Date'] })
  vi.setSystemTime(NOW)
  useAuthStore.getState().login('a', 'r', null, 'player01', ['CustomerWeb'], 'Customer', [], 2)
})

afterEach(() => vi.useRealTimers())

describe('MyBetsPage, open bets', () => {
  it('lists the open bets with their plays, stake and what they win, and what is at risk', async () => {
    api.getWagersByCustomer.mockResolvedValue(paged([
      wager({ id: 12, wagerType: 'Parlay', riskAmount: 25, winAmount: 66.11, items: [
        leg({ id: 2, legNumber: 2, itemType: 'Total', side: 'Under', pointsAtTimeOfWager: 44.5, homeTeam: 'Packers', awayTeam: '49ers' }),
        leg({ id: 1, legNumber: 1 }),
      ] }),
      wager({ id: 11, ticketNumber: '060BF4115876DD4C3DFAB47D756E93AF' }),
    ], { totalCount: 2 }))
    renderBets()

    const parlay = await screen.findByRole('article', { name: 'Bet #12' })
    expect(api.getWagersByCustomer).toHaveBeenCalledWith(2, { status: 'open', pageSize: 200 })
    expect(within(parlay).getByText('Parlay')).toBeInTheDocument()
    expect(within(parlay).getAllByRole('listitem').map((li) => li.firstElementChild?.firstElementChild?.textContent)).toEqual([
      'Chiefs +3 (-110)', 'Under 44.5 (-110)',
    ])
    expect(within(parlay).getByText('Open')).toBeInTheDocument()
    expect(parlay).toHaveTextContent('Risk $25.00 · To win $66.11')
    expect(parlay).toHaveTextContent('Placed Tue Dec 8, 6:30 PM')
    const straight = screen.getByRole('article', { name: 'Bet #11' })
    expect(within(straight).getByText('Bet #11')).toBeInTheDocument()
    expect(straight).not.toHaveTextContent('060BF411')
    expect(screen.getByTestId('open-summary')).toHaveTextContent('2 open bets · $135.00 at risk · $166.11 to win')
    expect(screen.getByRole('tab', { name: 'Open' })).toHaveAttribute('aria-selected', 'true')
  })

  it('says how many there are when more are open than one list shows', async () => {
    api.getWagersByCustomer.mockResolvedValue(paged([wager()], { totalCount: 250 }))
    renderBets()

    expect(await screen.findByTestId('open-summary')).toHaveTextContent('250 open bets · $110.00 at risk · $100.00 to win (the latest 1 shown)')
  })

  it('says when there are no open bets', async () => {
    api.getWagersByCustomer.mockResolvedValue(paged([]))
    renderBets()

    expect(await screen.findByText('You have no open bets.')).toBeInTheDocument()
  })

  it('reports a failed load', async () => {
    api.getWagersByCustomer.mockRejectedValue(httpError(503))
    renderBets()

    expect(await screen.findByText('Your bets could not be loaded.')).toBeInTheDocument()
  })

  it('sends staff and agents, who have no bets of their own, to the sports', async () => {
    useAuthStore.getState().login('a', 'r', 5, 'agent5', ['Agent'], 'Agent', [])
    renderBets()

    await waitFor(() => expect(screen.getByTestId('location')).toHaveTextContent('/sports'))
    expect(api.getWagersByCustomer).not.toHaveBeenCalled()
  })
})

describe('MyBetsPage, settled bets', () => {
  const graded = (day: number, hour: number): string => new Date(2026, 11, day, hour).toISOString()

  it("asks for this week's settled bets, Monday to Monday in the player's time", async () => {
    api.getWagersByCustomer.mockResolvedValue(paged([]))
    renderBets('/bets?view=settled')

    expect(await screen.findByText('No bets were settled this week.')).toBeInTheDocument()
    expect(api.getWagersByCustomer).toHaveBeenCalledWith(2, {
      status: 'settled', from: new Date(2026, 11, 7), to: new Date(2026, 11, 14), pageSize: 200,
    })
    expect(screen.getByTestId('week-label')).toHaveTextContent('This week · Dec 7 – Dec 13')
    expect(screen.getByRole('tab', { name: 'Settled' })).toHaveAttribute('aria-selected', 'true')
    expect(screen.getByRole('button', { name: 'Next week →' })).toBeDisabled()
  })

  it('shows what each day and the week came to, and the bets of each day, latest day first', async () => {
    api.getWagersByCustomer.mockResolvedValue(paged([
      wager({ id: 21, status: 'Won', actualPayout: 210, gradedAt: graded(8, 22) }),
      wager({ id: 22, status: 'Lost', actualPayout: 0, riskAmount: 50, gradedAt: graded(8, 23) }),
      wager({ id: 23, status: 'Push', actualPayout: 110, gradedAt: graded(9, 1) }),
      wager({ id: 24, status: 'Lost', actualPayout: 0, riskAmount: 30, gradedAt: graded(9, 2) }),
    ]))
    renderBets('/bets?view=settled')

    const table = await screen.findByRole('table', { name: 'Daily figures' })
    const rows = within(table).getAllByRole('row').slice(1).map((row) => within(row).getAllByRole('cell').map((cell) => cell.textContent))
    expect(rows).toEqual([
      ['0', '$0.00'], ['2', '+$50.00'], ['2', '-$30.00'], ['0', '$0.00'], ['0', '$0.00'], ['0', '$0.00'], ['0', '$0.00'], ['4', '+$20.00'],
    ])
    expect(screen.getByTestId('week-net')).toHaveTextContent('+$20.00')
    expect(screen.getAllByRole('region').map((r) => r.getAttribute('aria-label'))).toEqual(['Wednesday, Dec 9', 'Tuesday, Dec 8'])
    expect(within(screen.getByRole('article', { name: 'Bet #21' })).getByTestId('wager-net')).toHaveTextContent('+$100.00')
    expect(within(screen.getByRole('article', { name: 'Bet #22' })).getByTestId('wager-net')).toHaveTextContent('-$50.00')
  })

  it("shows one day's bets when the day is picked, and the week again when it is picked again", async () => {
    api.getWagersByCustomer.mockResolvedValue(paged([
      wager({ id: 21, status: 'Won', actualPayout: 210, gradedAt: graded(8, 22) }),
      wager({ id: 23, status: 'Push', actualPayout: 110, gradedAt: graded(9, 1) }),
    ]))
    renderBets('/bets?view=settled')

    const tuesday = await screen.findByRole('button', { name: 'Tuesday, Dec 8' })
    expect(screen.queryByRole('button', { name: 'Monday, Dec 7' })).not.toBeInTheDocument()
    await userEvent.click(tuesday)

    expect(tuesday).toHaveAttribute('aria-pressed', 'true')
    expect(screen.getAllByRole('article').map((a) => a.getAttribute('aria-label'))).toEqual(['Bet #21'])
    await userEvent.click(tuesday)
    expect(screen.getAllByRole('article')).toHaveLength(2)
  })

  it('goes back a week at a time and forward again to this week', async () => {
    api.getWagersByCustomer.mockResolvedValue(paged([]))
    renderBets('/bets?view=settled')

    await userEvent.click(await screen.findByRole('button', { name: '← Previous week' }))
    expect(screen.getByTestId('week-label')).toHaveTextContent('Last week · Nov 30 – Dec 6')
    await waitFor(() => expect(api.getWagersByCustomer).toHaveBeenLastCalledWith(2, {
      status: 'settled', from: new Date(2026, 10, 30), to: new Date(2026, 11, 7), pageSize: 200,
    }))
    await userEvent.click(screen.getByRole('button', { name: '← Previous week' }))
    expect(screen.getByTestId('week-label')).toHaveTextContent('Week of · Nov 23 – Nov 29')

    await userEvent.click(screen.getByRole('button', { name: 'Next week →' }))
    await userEvent.click(screen.getByRole('button', { name: 'Next week →' }))
    expect(screen.getByTestId('week-label')).toHaveTextContent('This week')
  })

  it('says when the week has more settled bets than one list holds', async () => {
    api.getWagersByCustomer.mockResolvedValue(paged([wager({ status: 'Won', actualPayout: 210, gradedAt: graded(9, 1) })], { totalCount: 300 }))
    renderBets('/bets?view=settled')

    expect(await screen.findByText(/the figures count the latest 1/)).toBeInTheDocument()
  })

  it('reports a failed load', async () => {
    api.getWagersByCustomer.mockRejectedValue(httpError(500))
    renderBets('/bets?view=settled')

    expect(await screen.findByText('Your bets could not be loaded.')).toBeInTheDocument()
  })

  it('switches between the open and settled bets', async () => {
    api.getWagersByCustomer.mockResolvedValue(paged([]))
    renderBets()

    await userEvent.click(await screen.findByRole('tab', { name: 'Settled' }))
    expect(await screen.findByText('No bets were settled this week.')).toBeInTheDocument()
    await userEvent.click(screen.getByRole('tab', { name: 'Open' }))
    expect(await screen.findByText('You have no open bets.')).toBeInTheDocument()
  })
})

describe('MyBetsPage, report periods', () => {
  const graded = (month: number, day: number): string => new Date(2026, month, day, 12).toISOString()

  it("narrows the open bets to today's or this week's, from a link or a button", async () => {
    api.getWagersByCustomer.mockResolvedValue(paged([]))
    renderBets('/bets?range=today')

    expect(await screen.findByText('You placed no bets still open today.')).toBeInTheDocument()
    expect(api.getWagersByCustomer).toHaveBeenCalledWith(2, { status: 'open', from: new Date(2026, 11, 9), pageSize: 200 })
    expect(screen.getByRole('button', { name: 'Today' })).toHaveAttribute('aria-pressed', 'true')

    await userEvent.click(screen.getByRole('button', { name: 'This week' }))
    expect(await screen.findByText('You placed no bets still open this week.')).toBeInTheDocument()
    expect(api.getWagersByCustomer).toHaveBeenLastCalledWith(2, { status: 'open', from: new Date(2026, 11, 7), pageSize: 200 })

    await userEvent.click(screen.getByRole('button', { name: 'All' }))
    expect(await screen.findByText('You have no open bets.')).toBeInTheDocument()
    expect(api.getWagersByCustomer).toHaveBeenLastCalledWith(2, { status: 'open', pageSize: 200 })
  })

  it('ignores a period the open bets do not offer', async () => {
    api.getWagersByCustomer.mockResolvedValue(paged([]))
    renderBets('/bets?range=90d')

    expect(await screen.findByText('You have no open bets.')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'All' })).toHaveAttribute('aria-pressed', 'true')
  })

  it('shows the last four weeks of settled bets week by week, newest first, then the bets', async () => {
    api.getWagersByCustomer.mockResolvedValue(paged([
      wager({ id: 31, status: 'Won', actualPayout: 210, gradedAt: graded(11, 8) }),
      wager({ id: 32, status: 'Lost', actualPayout: 0, riskAmount: 40, gradedAt: graded(10, 24) }),
      wager({ id: 33, status: 'Lost', actualPayout: 0, riskAmount: 25, gradedAt: graded(10, 16) }),
    ]))
    renderBets('/bets?view=settled&range=4w')

    const table = await screen.findByRole('table', { name: 'Weekly figures' })
    expect(api.getWagersByCustomer).toHaveBeenCalledWith(2, { status: 'settled', from: new Date(2026, 10, 16), pageSize: 200 })
    const rows = within(table).getAllByRole('row').slice(1).map((row) => row.textContent)
    expect(rows).toEqual([
      'Dec 7 – Dec 131+$100.00',
      'Nov 30 – Dec 60$0.00',
      'Nov 23 – Nov 291-$40.00',
      'Nov 16 – Nov 221-$25.00',
      'Last 4 weeks3+$35.00',
    ])
    expect(screen.getByTestId('stretch-net')).toHaveTextContent('+$35.00')
    expect(screen.getAllByRole('article').map((a) => a.getAttribute('aria-label'))).toEqual(['Bet #31', 'Bet #32', 'Bet #33'])
    expect(screen.getByRole('button', { name: 'Last 4 weeks' })).toHaveAttribute('aria-pressed', 'true')
    expect(screen.queryByTestId('week-label')).not.toBeInTheDocument()
  })

  it('reaches back 90 days, says when nothing was settled and when the list is cut short', async () => {
    api.getWagersByCustomer.mockResolvedValue(paged([]))
    renderBets('/bets?view=settled')

    await userEvent.click(await screen.findByRole('button', { name: 'Last 90 days' }))
    expect(await screen.findByText('No bets were settled in this period.')).toBeInTheDocument()
    expect(api.getWagersByCustomer).toHaveBeenLastCalledWith(2, { status: 'settled', from: new Date(2026, 8, 11), pageSize: 200 })
    expect(within(screen.getByRole('table', { name: 'Weekly figures' })).getAllByRole('row')).toHaveLength(16)

    api.getWagersByCustomer.mockResolvedValue(paged([wager({ status: 'Won', actualPayout: 210, gradedAt: graded(11, 8) })], { totalCount: 900 }))
    await userEvent.click(screen.getByRole('button', { name: 'Last 4 weeks' }))
    expect(await screen.findByText(/the figures count the latest 1\./)).toBeInTheDocument()

    await userEvent.click(screen.getByRole('button', { name: 'This week' }))
    expect(await screen.findByTestId('week-label')).toHaveTextContent('This week')
  })

  it('reports a failed load of a longer stretch', async () => {
    api.getWagersByCustomer.mockRejectedValue(httpError(500))
    renderBets('/bets?view=settled&range=90d')

    expect(screen.getByText('Loading your bets…')).toBeInTheDocument()
    expect(await screen.findByText('Your bets could not be loaded.')).toBeInTheDocument()
  })
})

describe('WagerTicket', () => {
  it('shows a teaser with its name, the result of each settled play, and a push as nothing won', () => {
    render(<WagerTicket wager={wager({
      wagerType: 'Teaser', status: 'Push', actualPayout: 110, gradedAt: new Date(2026, 11, 9, 1).toISOString(),
      teaser: { teaserId: 4, name: '6pt Football', ties: 'Push', payCard: [] },
      items: [leg({ status: 'Push' }), leg({ id: 2, legNumber: 2, status: 'Pending' }), leg({ id: 3, legNumber: 3, status: 'NoAction' })],
    })} />)

    expect(screen.getByText('Teaser · 6pt Football')).toBeInTheDocument()
    expect(screen.getAllByText('Push')).toHaveLength(2)
    expect(screen.getByText('No Action')).toBeInTheDocument()
    expect(screen.getByTestId('wager-net')).toHaveTextContent('$0.00')
    expect(screen.getByRole('article')).toHaveTextContent('Settled Wed Dec 9, 1:00 AM')
  })
})

describe('money and bet results', () => {
  it('formats dollars, with a sign on a result', () => {
    expect(money(1234.5)).toBe('$1,234.50')
    expect(signedMoney(12.5)).toBe('+$12.50')
    expect(signedMoney(-10)).toBe('-$10.00')
    expect(signedMoney(0)).toBe('$0.00')
  })

  it.each([
    ['Won', 210, 100],
    ['Lost', 0, -110],
    ['Lost', null, -110],
    ['Push', 110, 0],
    ['NoAction', null, 0],
    ['Won', null, 0],
    ['Pending', null, 0],
    ['Cancelled', null, 0],
  ] as const)('a %s bet with payout %s comes to %s', (status, actualPayout, net) => {
    expect(wagerNet({ status, actualPayout, riskAmount: 110 })).toBe(net)
  })
})
