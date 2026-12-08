// @vitest-environment jsdom
import { describe, it, expect, vi, beforeEach } from 'vitest'
import { render, screen, waitFor } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router-dom'
import { WagerConfirmationPage } from '@/pages/WagerConfirmationPage'
import { bettingApi } from '@/api/bettingApi'
import { useWagerDraftStore } from '@/stores/wagerDraftStore'
import { useAuthStore } from '@/stores/authStore'

vi.mock('@/api/bettingApi', () => ({
  bettingApi: { quoteWager: vi.fn(), createWager: vi.fn() },
}))

function renderPage(): void {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <QueryClientProvider client={client}>
      <MemoryRouter>
        <WagerConfirmationPage />
      </MemoryRouter>
    </QueryClientProvider>,
  )
}

describe('WagerConfirmationPage', () => {
  beforeEach(() => {
    useAuthStore.getState().logout()
    vi.mocked(bettingApi.quoteWager).mockReset()
    useWagerDraftStore.setState({
      customerId: 1,
      wagerType: 'Straight',
      teaserId: null,
      continueOnPush: false,
      riskAmount: '160',
      items: [
        {
          gamePeriodId: 7,
          homeTeam: 'Team A',
          awayTeam: 'Team B',
          periodDescription: 'Full Game',
          itemType: 'MoneyLine',
          side: 'Home',
          line: -150,
        },
      ],
    })
  })

  it("shows the price the customer's agent offers, not the posted one", async () => {
    vi.mocked(bettingApi.quoteWager).mockResolvedValue({
      customerId: 1,
      wagerType: 'Straight',
      riskAmount: 160,
      winAmount: 100,
      teaser: null,
      continueOnPush: false,
      items: [
        {
          gamePeriodId: 7,
          itemType: 'MoneyLine',
          side: 'Home',
          lineAtTimeOfWager: -160,
          pointsAtTimeOfWager: null,
          riskAmount: null,
          winAmount: null,
        },
      ],
    })

    renderPage()

    expect(await screen.findByText('Team A ML (-160)')).toBeInTheDocument()
    expect(screen.getByTestId('quoted-win')).toHaveTextContent('$100.00')
    expect(screen.getByRole('button', { name: 'Submit Wager' })).toBeEnabled()
  })

  it('prices a teaser with the teaser picked and shows the teased points', async () => {
    useWagerDraftStore.setState({
      wagerType: 'Teaser',
      teaserId: 4,
      riskAmount: '110',
      items: [{ ...useWagerDraftStore.getState().items[0]!, itemType: 'Spread', side: 'Home', line: -110 }],
    })
    vi.mocked(bettingApi.quoteWager).mockResolvedValue({
      customerId: 1,
      wagerType: 'Teaser',
      riskAmount: 110,
      winAmount: 100,
      teaser: { teaserId: 4, name: '6pt Football', ties: 'Push', payCard: [{ legs: 2, price: -110 }] },
      continueOnPush: false,
      items: [
        {
          gamePeriodId: 7,
          itemType: 'Spread',
          side: 'Home',
          lineAtTimeOfWager: -110,
          pointsAtTimeOfWager: 2.5,
          riskAmount: null,
          winAmount: null,
        },
      ],
    })

    renderPage()

    expect(await screen.findByText('Team A +2.5 (-110)')).toBeInTheDocument()
    expect(screen.getByTestId('teaser-name')).toHaveTextContent('6pt Football')
    expect(vi.mocked(bettingApi.quoteWager).mock.calls[0]![0]).toMatchObject({ wagerType: 'Teaser', teaserId: 4 })
    expect(vi.mocked(bettingApi.quoteWager).mock.calls[0]![0]).not.toHaveProperty('continueOnPush')
    expect(screen.getByText(/Lines include the customer's agent adjustments/)).toBeInTheDocument()
  })

  it('tells a player its teaser prices are its own, without the back-office wording', async () => {
    useAuthStore.getState().login('a', 'r', null, 'player01', ['CustomerWeb'], 'Customer', [], 1)
    useWagerDraftStore.setState({
      wagerType: 'Teaser',
      teaserId: 4,
      items: [{ ...useWagerDraftStore.getState().items[0]!, itemType: 'Spread', side: 'Home', line: -3 }],
    })
    vi.mocked(bettingApi.quoteWager).mockRejectedValue(new Error('pending'))

    renderPage()

    expect(screen.getByText(/the price is the teaser's pay card\. These are your prices/)).toBeInTheDocument()
    expect(screen.queryByText(/agent/)).not.toBeInTheDocument()
    expect(await screen.findByText(/cannot be priced/)).toBeInTheDocument()
  })

  it('shows what each play of an if-bet wins and sends continue-on-push', async () => {
    useWagerDraftStore.setState({ wagerType: 'IfBet', continueOnPush: true, riskAmount: '110' })
    vi.mocked(bettingApi.quoteWager).mockResolvedValue({
      customerId: 1,
      wagerType: 'IfBet',
      riskAmount: 110,
      winAmount: 73.33,
      teaser: null,
      continueOnPush: true,
      items: [
        {
          gamePeriodId: 7,
          itemType: 'MoneyLine',
          side: 'Home',
          lineAtTimeOfWager: -150,
          pointsAtTimeOfWager: null,
          riskAmount: 110,
          winAmount: 73.33,
        },
      ],
    })

    renderPage()

    expect(await screen.findByTestId('leg-win')).toHaveTextContent('to win $73.33')
    expect(screen.getByText('Risk Amount (each play)')).toBeInTheDocument()
    expect(vi.mocked(bettingApi.quoteWager).mock.calls[0]![0]).toMatchObject({ wagerType: 'IfBet', continueOnPush: true })
    expect(vi.mocked(bettingApi.quoteWager).mock.calls[0]![0]).not.toHaveProperty('teaserId')
  })

  it('shows a reverse as its if-bets and their total risk', async () => {
    useWagerDraftStore.setState({
      wagerType: 'ActionReverse',
      riskAmount: '110',
      items: [
        { gamePeriodId: 7, homeTeam: 'Team A', awayTeam: 'Team B', periodDescription: 'Full Game', itemType: 'MoneyLine', side: 'Home', line: -150 },
        { gamePeriodId: 8, homeTeam: 'Team C', awayTeam: 'Team D', periodDescription: 'Full Game', itemType: 'MoneyLine', side: 'Away', line: 130 },
      ],
    })
    vi.mocked(bettingApi.quoteWager).mockResolvedValue({
      customerId: 1,
      wagerType: 'ActionReverse',
      riskAmount: 220,
      winAmount: 432.66,
      teaser: null,
      continueOnPush: true,
      items: [],
    })

    renderPage()

    await waitFor(() => expect(screen.getByTestId('total-risk')).toHaveTextContent('$220.00'))
    expect(screen.getByText('Total Risk (2 if-bets)')).toBeInTheDocument()
    expect(screen.getByText('Risk Amount (each if-bet)')).toBeInTheDocument()
    expect(vi.mocked(bettingApi.quoteWager).mock.calls[0]![0]).not.toHaveProperty('continueOnPush')
  })

  it('cannot be submitted when the wager cannot be priced', async () => {
    vi.mocked(bettingApi.quoteWager).mockRejectedValue(new Error('422'))

    renderPage()

    expect(await screen.findByText(/cannot be priced/)).toBeInTheDocument()
    await waitFor(() => expect(screen.getByRole('button', { name: 'Submit Wager' })).toBeDisabled())
  })
})
