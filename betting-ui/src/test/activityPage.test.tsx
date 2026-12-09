// @vitest-environment jsdom
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest'
import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ActivityPage } from '@/pages/ActivityPage'
import { accountsApi } from '@/api/accountsApi'
import { useAuthStore } from '@/stores/authStore'
import type { AccountTransaction } from '@/types/account'
import { httpError, paged, renderAt } from './pageHelpers'

vi.mock('@/api/accountsApi', () => ({ accountsApi: { getAccount: vi.fn(), getTransactions: vi.fn() } }))
const api = vi.mocked(accountsApi)

/** Wednesday, December 9 2026, noon local time. */
const NOW = new Date(2026, 11, 9, 12)

function transaction(overrides: Partial<AccountTransaction> = {}): AccountTransaction {
  return {
    id: 1, customerId: 2, code: 'Credit', type: 'Wire', amount: 500, balanceBefore: 0, balanceAfter: 500,
    description: 'Deposit', reference: null, transactionDate: new Date(2026, 11, 8, 9, 15).toISOString(), ...overrides,
  }
}

function renderActivity(at = '/account/activity'): void {
  renderAt(<ActivityPage />, { path: '/account/activity', at })
}

beforeEach(() => {
  vi.resetAllMocks()
  vi.useFakeTimers({ toFake: ['Date'] })
  vi.setSystemTime(NOW)
  useAuthStore.getState().login('a', 'r', null, 'player01', ['CustomerWeb'], 'Customer', [], 2)
})

afterEach(() => vi.useRealTimers())

describe('ActivityPage', () => {
  it("lists this week's postings, newest first, with what each did to the balance", async () => {
    api.getTransactions.mockResolvedValue(paged([
      transaction({ id: 3, code: 'Debit', type: 'WagerSettlement', amount: 110, balanceAfter: 390, description: 'Bet #11 lost', transactionDate: new Date(2026, 11, 9, 1).toISOString() }),
      transaction({ id: 2, code: 'Credit', type: 'CreditAdjustment', amount: 0, balanceAfter: 500, description: null }),
      transaction({ id: 1 }),
    ]))
    renderActivity()

    const table = await screen.findByRole('table', { name: 'Transactions' })
    expect(api.getTransactions).toHaveBeenCalledWith(2, { from: new Date(2026, 11, 7), excludeWagers: false, pageSize: 200 })
    const rows = within(table).getAllByRole('row').slice(1).map((row) => within(row).getAllByRole('cell').map((cell) => cell.textContent))
    expect(rows).toEqual([
      ['Wed Dec 9, 1:00 AM', 'Wager', 'Bet #11 lost', '-$110.00', '$390.00'],
      ['Tue Dec 8, 9:15 AM', 'Credit adjustment', '—', '$0.00', '$500.00'],
      ['Tue Dec 8, 9:15 AM', 'Wire', 'Deposit', '+$500.00', '$500.00'],
    ])
    expect(screen.getByTestId('activity-summary')).toHaveTextContent('3 transactions · +$390.00 net')
    expect(screen.getByRole('tab', { name: 'All activity' })).toHaveAttribute('aria-selected', 'true')
    expect(screen.getByRole('button', { name: 'This week' })).toHaveAttribute('aria-pressed', 'true')
    expect(screen.getByRole('link', { name: '← Account' })).toHaveAttribute('href', '/account')
  })

  it('shows the non-wager actions over a longer period, from a link', async () => {
    api.getTransactions.mockResolvedValue(paged([transaction({ code: 'Debit', amount: 75, type: 'Cash' })]))
    renderActivity('/account/activity?kind=non-wager&range=90d')

    expect(await screen.findByTestId('activity-summary')).toHaveTextContent('1 transaction · -$75.00 net')
    expect(api.getTransactions).toHaveBeenCalledWith(2, { from: new Date(2026, 8, 11), excludeWagers: true, pageSize: 200 })
    expect(screen.getByRole('tab', { name: 'Non-wager' })).toHaveAttribute('aria-selected', 'true')
    expect(screen.getByRole('button', { name: 'Last 90 days' })).toHaveAttribute('aria-pressed', 'true')
  })

  it('switches kind and period, keeping the other choice', async () => {
    api.getTransactions.mockResolvedValue(paged([]))
    renderActivity('/account/activity?range=4w')

    expect(await screen.findByText('No activity in this period.')).toBeInTheDocument()
    expect(api.getTransactions).toHaveBeenLastCalledWith(2, { from: new Date(2026, 10, 16), excludeWagers: false, pageSize: 200 })

    await userEvent.click(screen.getByRole('tab', { name: 'Non-wager' }))
    expect(await screen.findByText('No deposits, withdrawals or adjustments in this period.')).toBeInTheDocument()
    expect(api.getTransactions).toHaveBeenLastCalledWith(2, { from: new Date(2026, 10, 16), excludeWagers: true, pageSize: 200 })

    await userEvent.click(screen.getByRole('button', { name: 'This week' }))
    await waitFor(() => expect(api.getTransactions).toHaveBeenLastCalledWith(2, { from: new Date(2026, 11, 7), excludeWagers: true, pageSize: 200 }))

    await userEvent.click(screen.getByRole('tab', { name: 'All activity' }))
    await waitFor(() => expect(api.getTransactions).toHaveBeenLastCalledWith(2, { from: new Date(2026, 11, 7), excludeWagers: false, pageSize: 200 }))
  })

  it('falls back to this week for a period it does not offer, and says when the list is cut short', async () => {
    api.getTransactions.mockResolvedValue(paged([transaction()], { totalCount: 450 }))
    renderActivity('/account/activity?range=today')

    expect(await screen.findByTestId('activity-summary')).toHaveTextContent('450 transactions · +$500.00 net of the latest 1 shown')
    expect(screen.getByRole('button', { name: 'This week' })).toHaveAttribute('aria-pressed', 'true')
  })

  it('reports activity it cannot load', async () => {
    api.getTransactions.mockRejectedValue(httpError(503))
    renderActivity()

    expect(screen.getByText('Loading your activity…')).toBeInTheDocument()
    expect(await screen.findByText('Your activity could not be loaded.')).toBeInTheDocument()
  })

  it('sends staff and agents, who have no account here, to the sports', async () => {
    useAuthStore.getState().login('a', 'r', 5, 'agent5', ['Agent'], 'Agent', [])
    renderActivity()

    await waitFor(() => expect(screen.getByTestId('location')).toHaveTextContent('/sports'))
    expect(api.getTransactions).not.toHaveBeenCalled()
  })
})
