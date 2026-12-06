// @vitest-environment jsdom
import { describe, it, expect, vi, beforeEach } from 'vitest'
import { render, screen, waitFor } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router-dom'
import { WagerConfirmationPage } from '@/pages/WagerConfirmationPage'
import { bettingApi } from '@/api/bettingApi'
import { useWagerDraftStore } from '@/stores/wagerDraftStore'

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
    vi.mocked(bettingApi.quoteWager).mockReset()
    useWagerDraftStore.setState({
      customerId: 1,
      wagerType: 'Straight',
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
      items: [{ gamePeriodId: 7, itemType: 'MoneyLine', side: 'Home', lineAtTimeOfWager: -160, pointsAtTimeOfWager: null }],
    })

    renderPage()

    expect(await screen.findByText('Team A ML (-160)')).toBeInTheDocument()
    expect(screen.getByTestId('quoted-win')).toHaveTextContent('$100.00')
    expect(screen.getByRole('button', { name: 'Submit Wager' })).toBeEnabled()
  })

  it('cannot be submitted when the wager cannot be priced', async () => {
    vi.mocked(bettingApi.quoteWager).mockRejectedValue(new Error('422'))

    renderPage()

    expect(await screen.findByText(/cannot be priced/)).toBeInTheDocument()
    await waitFor(() => expect(screen.getByRole('button', { name: 'Submit Wager' })).toBeDisabled())
  })
})
