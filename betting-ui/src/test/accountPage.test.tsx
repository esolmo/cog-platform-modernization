// @vitest-environment jsdom
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest'
import { screen, waitFor, within } from '@testing-library/react'
import { AccountPage } from '@/pages/AccountPage'
import { accountsApi } from '@/api/accountsApi'
import { bettingApi } from '@/api/bettingApi'
import { useAuthStore } from '@/stores/authStore'
import type { Wager } from '@/types/betting'
import { httpError, paged, renderAt } from './pageHelpers'

vi.mock('@/api/accountsApi', () => ({ accountsApi: { getAccount: vi.fn() } }))
vi.mock('@/api/bettingApi', () => ({ bettingApi: { getWagersByCustomer: vi.fn() } }))
const accounts = vi.mocked(accountsApi)
const betting = vi.mocked(bettingApi)

const ACCOUNT = {
  id: 2, loginName: 'player01', status: 'Active',
  balance: {
    creditLimit: 500, wagerLimit: 250, currentBalance: 3, pendingWagerBalance: 20, pendingWagerCount: 2,
    availableCredit: 483, freePlayBalance: 0,
  },
}

function settled(status: Wager['status'], riskAmount: number, actualPayout: number): Wager {
  return {
    id: riskAmount, customerId: 2, customerLoginName: 'player01', placedBy: 'player01', wagerType: 'Straight', status,
    riskAmount, winAmount: 100, actualPayout, ticketNumber: null, createdAt: '2026-12-08T12:00:00Z',
    gradedAt: '2026-12-08T20:00:00Z', teaser: null, continueOnPush: false, items: [],
  }
}

function renderAccount(): void {
  renderAt(<AccountPage />, { path: '/account', at: '/account' })
}

beforeEach(() => {
  vi.resetAllMocks()
  vi.useFakeTimers({ toFake: ['Date'] })
  vi.setSystemTime(new Date(2026, 11, 9, 12))
  useAuthStore.getState().login('a', 'r', null, 'player01', ['CustomerWeb'], 'Customer', [], 2)
  accounts.getAccount.mockResolvedValue(ACCOUNT)
  betting.getWagersByCustomer.mockResolvedValue(paged([settled('Won', 110, 210), settled('Lost', 50, 0)]))
})

afterEach(() => vi.useRealTimers())

describe('AccountPage', () => {
  it("shows the player's balance, pending, available, limits and this week's figure", async () => {
    renderAccount()

    expect(await screen.findByTestId('account-balance')).toHaveTextContent('$3.00')
    expect(screen.getByText('player01 · Active')).toBeInTheDocument()
    expect(screen.getByTestId('account-pending')).toHaveTextContent('$20.00')
    expect(screen.getByText('2 open bets')).toBeInTheDocument()
    expect(screen.getByTestId('account-available')).toHaveTextContent('$483.00')
    expect(screen.getByTestId('account-credit')).toHaveTextContent('$500.00')
    expect(screen.getByTestId('account-wager-limit')).toHaveTextContent('$250.00')
    expect(await screen.findByText('+$50.00')).toBeInTheDocument()
    expect(betting.getWagersByCustomer).toHaveBeenCalledWith(2, {
      status: 'settled', from: new Date(2026, 11, 7), to: new Date(2026, 11, 14), pageSize: 200,
    })
    expect(screen.queryByTestId('account-free-play')).not.toBeInTheDocument()
  })

  it('lists the reports, each linking to its page and period', async () => {
    renderAccount()

    const reporting = await screen.findByRole('region', { name: 'Reporting' })
    const links = within(reporting).getAllByRole('link').map((link) => [link.getAttribute('aria-label'), link.getAttribute('href')])
    expect(links).toEqual([
      ['All activity: This week', '/account/activity?range=week'],
      ['All activity: Last 4 weeks', '/account/activity?range=4w'],
      ['All activity: Last 90 days', '/account/activity?range=90d'],
      ['Non-wager actions: Last 4 weeks', '/account/activity?kind=non-wager&range=4w'],
      ['Non-wager actions: Last 90 days', '/account/activity?kind=non-wager&range=90d'],
      ['Pending wagers: Today', '/bets?range=today'],
      ['Pending wagers: This week', '/bets?range=week'],
      ['Pending wagers: All pending', '/bets'],
      ['Graded wagers: This week', '/bets?view=settled'],
      ['Graded wagers: Last 4 weeks', '/bets?view=settled&range=4w'],
      ['Graded wagers: Last 90 days', '/bets?view=settled&range=90d'],
    ])
  })

  it('shows free play when there is some, and one open bet in the singular', async () => {
    accounts.getAccount.mockResolvedValue({ ...ACCOUNT, balance: { ...ACCOUNT.balance, freePlayBalance: 25, pendingWagerCount: 1 } })
    renderAccount()

    expect(await screen.findByTestId('account-free-play')).toHaveTextContent('$25.00')
    expect(screen.getByText('1 open bet')).toBeInTheDocument()
  })

  it("shows a dash for this week when the bets cannot be read, and dots while they load", async () => {
    let fail: (error: unknown) => void = () => {}
    betting.getWagersByCustomer.mockReturnValue(new Promise((_, reject) => { fail = reject }))
    renderAccount()

    expect(await screen.findByTestId('account-week')).toHaveTextContent('…')
    fail(httpError(503))
    await waitFor(() => expect(screen.getByTestId('account-week')).toHaveTextContent('—'))
  })

  it('reports an account it cannot load', async () => {
    accounts.getAccount.mockRejectedValue(httpError(503))
    renderAccount()

    expect(screen.getByText('Loading your account…')).toBeInTheDocument()
    expect(await screen.findByText('Your account could not be loaded.')).toBeInTheDocument()
  })

  it('sends staff and agents, who have no account here, to the sports', async () => {
    useAuthStore.getState().login('a', 'r', 5, 'agent5', ['Agent'], 'Agent', [])
    renderAccount()

    await waitFor(() => expect(screen.getByTestId('location')).toHaveTextContent('/sports'))
    expect(accounts.getAccount).not.toHaveBeenCalled()
  })
})
