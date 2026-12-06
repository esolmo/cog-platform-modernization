// @vitest-environment jsdom
import { describe, it, expect, vi, beforeEach } from 'vitest'
import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router-dom'
import { WagerEntryPage } from '@/pages/WagerEntryPage'
import { bettingApi } from '@/api/bettingApi'
import { useWagerDraftStore, type WagerDraftItem } from '@/stores/wagerDraftStore'

vi.mock('@/api/bettingApi', () => ({
  bettingApi: { getTeasers: vi.fn() },
}))

const navigate = vi.fn()
vi.mock('react-router-dom', async (importOriginal) => ({
  ...(await importOriginal<typeof import('react-router-dom')>()),
  useNavigate: () => navigate,
}))

function play(gamePeriodId: number, itemType: WagerDraftItem['itemType']): WagerDraftItem {
  return {
    gamePeriodId,
    homeTeam: `Home ${gamePeriodId}`,
    awayTeam: `Away ${gamePeriodId}`,
    periodDescription: 'Full Game',
    itemType,
    side: itemType === 'Total' ? 'Over' : 'Home',
    line: -110,
  }
}

function renderPage(): void {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <QueryClientProvider client={client}>
      <MemoryRouter>
        <WagerEntryPage />
      </MemoryRouter>
    </QueryClientProvider>,
  )
}

async function fillCustomerAndAmount(): Promise<void> {
  await userEvent.type(screen.getByLabelText('Customer ID'), '1')
  await userEvent.type(screen.getByLabelText('Risk Amount ($)'), '110')
}

describe('WagerEntryPage', () => {
  beforeEach(() => {
    navigate.mockReset()
    useWagerDraftStore.getState().clearDraft()
    useWagerDraftStore.setState({ items: [play(1, 'Spread'), play(2, 'Total')] })
    vi.mocked(bettingApi.getTeasers).mockReset()
    vi.mocked(bettingApi.getTeasers).mockResolvedValue([
      {
        id: 4,
        name: '6pt Football',
        description: null,
        ties: 'Push',
        minPicks: 2,
        maxPicks: 3,
        isSuspended: false,
        sportRules: [],
        payCard: [],
      },
    ])
  })

  it('does not offer reverses, which cannot be placed', () => {
    renderPage()

    expect(screen.queryByRole('option', { name: 'Reverse' })).not.toBeInTheDocument()
  })

  it('records the teaser picked', async () => {
    renderPage()
    await fillCustomerAndAmount()
    await userEvent.selectOptions(screen.getByLabelText('Wager Type'), 'Teaser')
    await userEvent.selectOptions(await screen.findByLabelText('Teaser'), await screen.findByRole('option', { name: '6pt Football (2–3 teams)' }))
    await userEvent.click(screen.getByRole('button', { name: 'Review Wager' }))

    expect(navigate).toHaveBeenCalledWith('/wager/confirm')
    expect(useWagerDraftStore.getState()).toMatchObject({ wagerType: 'Teaser', teaserId: 4, continueOnPush: false })
  })

  it('asks for a teaser before going on', async () => {
    renderPage()
    await fillCustomerAndAmount()
    await userEvent.selectOptions(screen.getByLabelText('Wager Type'), 'Teaser')
    await userEvent.click(screen.getByRole('button', { name: 'Review Wager' }))

    expect(await screen.findByText('Choose the teaser to place.')).toBeInTheDocument()
    expect(navigate).not.toHaveBeenCalled()
  })

  it('does not tease a moneyline', async () => {
    useWagerDraftStore.setState({ items: [play(1, 'Spread'), play(2, 'MoneyLine')] })
    renderPage()
    await fillCustomerAndAmount()
    await userEvent.selectOptions(screen.getByLabelText('Wager Type'), 'Teaser')
    await userEvent.selectOptions(await screen.findByLabelText('Teaser'), await screen.findByRole('option', { name: /6pt Football/ }))
    await userEvent.click(screen.getByRole('button', { name: 'Review Wager' }))

    expect(await screen.findByText('Only spread and total plays can be teased.')).toBeInTheDocument()
    expect(navigate).not.toHaveBeenCalled()
  })

  it('records whether an if-bet continues on push', async () => {
    renderPage()
    await fillCustomerAndAmount()
    await userEvent.selectOptions(screen.getByLabelText('Wager Type'), 'IfBet')
    await userEvent.click(screen.getByLabelText('Continue on push'))
    await userEvent.click(screen.getByRole('button', { name: 'Review Wager' }))

    expect(useWagerDraftStore.getState()).toMatchObject({ wagerType: 'IfBet', teaserId: null, continueOnPush: true })
    expect(bettingApi.getTeasers).not.toHaveBeenCalled()
  })
})
