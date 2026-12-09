// @vitest-environment jsdom
import { describe, it, expect, vi, beforeEach } from 'vitest'
import { render, screen } from '@testing-library/react'
import { AxiosError, AxiosHeaders } from 'axios'
import userEvent from '@testing-library/user-event'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router-dom'
import { WagerEntryPage } from '@/pages/WagerEntryPage'
import { bettingApi } from '@/api/bettingApi'
import { useWagerDraftStore, type WagerDraftItem } from '@/stores/wagerDraftStore'
import { useAuthStore } from '@/stores/authStore'

vi.mock('@/api/bettingApi', () => ({
  bettingApi: { getCustomerTeasers: vi.fn(), findCustomer: vi.fn(), getTeasers: vi.fn() },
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

const CUST1 = { id: 1, loginName: 'cust1', agentId: 2, status: 'Active', canWager: true }

function httpError(status: number): AxiosError {
  const headers = new AxiosHeaders()
  return new AxiosError('failed', String(status), { headers }, null, {
    status, statusText: '', headers, config: { headers }, data: {},
  })
}

/** Types the amount: on each pick for straights (one bet per pick), else the one amount. */
async function typeAmount(amount: string): Promise<void> {
  const single = screen.queryByLabelText('Risk Amount ($)')
  const fields = single === null ? screen.getAllByLabelText(/^Risk on /) : [single]
  for (const field of fields) await userEvent.type(field, amount)
}

/** Types the customer, leaves the field (which opens it) and types the amount; waits for the lookup to settle. */
async function fillCustomerAndAmount(customer = '1', { opens = true } = {}): Promise<void> {
  await userEvent.type(screen.getByLabelText('Customer (login or ID)'), customer)
  await typeAmount('110')
  if (opens) await screen.findByTestId('opened-customer')
}

const TEASER = {
  id: 4,
  name: '6pt Football',
  description: null,
  ties: 'Push' as const,
  minPicks: 2,
  maxPicks: 3,
  isSuspended: false,
  isBaseOffering: true,
  sportRules: [],
  payCard: [],
}

describe('WagerEntryPage', () => {
  beforeEach(() => {
    useAuthStore.getState().logout()
    navigate.mockReset()
    useWagerDraftStore.getState().clearDraft()
    useWagerDraftStore.setState({ items: [play(1, 'Spread'), play(2, 'Total')] })
    vi.mocked(bettingApi.findCustomer).mockReset()
    vi.mocked(bettingApi.findCustomer).mockResolvedValue(CUST1)
    vi.mocked(bettingApi.getCustomerTeasers).mockReset()
    vi.mocked(bettingApi.getCustomerTeasers).mockResolvedValue({
      customerId: 1,
      hasOwnList: false,
      listedTeaserIds: [],
      offered: [TEASER],
    })
  })

  it('opens the customer by login, shows it, and records its id and login on the slip', async () => {
    renderPage()
    await fillCustomerAndAmount('CUST1')

    expect(await screen.findByTestId('opened-customer')).toHaveTextContent('cust1 (#1) · Active')
    expect(bettingApi.findCustomer).toHaveBeenCalledWith('CUST1')
    await userEvent.click(screen.getByRole('button', { name: /^Review/ }))

    expect(navigate).toHaveBeenCalledWith('/wager/confirm')
    expect(useWagerDraftStore.getState()).toMatchObject({ customerId: 1, customerLoginName: 'cust1' })
  })

  it('says when no customer has that login or ID, and does not go on', async () => {
    vi.mocked(bettingApi.findCustomer).mockRejectedValue(httpError(404))
    renderPage()
    await fillCustomerAndAmount('nobody', { opens: false })

    expect(await screen.findByText('No customer with that login or ID.')).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: /^Review/ }))
    expect(navigate).not.toHaveBeenCalled()
    expect(useWagerDraftStore.getState().customerId).toBeNull()
  })

  it('does not take a wager for a customer who cannot wager', async () => {
    vi.mocked(bettingApi.findCustomer).mockResolvedValue({ ...CUST1, status: 'Suspended', canWager: false })
    renderPage()
    await fillCustomerAndAmount()

    expect(await screen.findByTestId('opened-customer')).toHaveTextContent('cannot wager (Suspended)')
    await userEvent.click(screen.getByRole('button', { name: /^Review/ }))

    expect(await screen.findByText('cust1 cannot wager (Suspended).')).toBeInTheDocument()
    expect(navigate).not.toHaveBeenCalled()
  })

  it('asks for the customer', async () => {
    renderPage()
    await typeAmount('110')
    await userEvent.click(screen.getByRole('button', { name: 'Review 2 Wagers' }))

    expect(await screen.findByText('Enter the customer login or ID')).toBeInTheDocument()
    expect(bettingApi.findCustomer).not.toHaveBeenCalled()
  })

  it('lists only the teasers offered to the customer entered', async () => {
    renderPage()
    await userEvent.selectOptions(screen.getByLabelText('Wager Type'), 'Teaser')

    expect(screen.getByRole('option', { name: 'Enter the customer first' })).toBeInTheDocument()
    expect(bettingApi.getCustomerTeasers).not.toHaveBeenCalled()

    await fillCustomerAndAmount()
    expect(await screen.findByRole('option', { name: '6pt Football (2–3 teams)' })).toBeInTheDocument()
    expect(bettingApi.getCustomerTeasers).toHaveBeenCalledWith(1)
  })

  it('says when a customer is offered no teasers', async () => {
    vi.mocked(bettingApi.getCustomerTeasers).mockResolvedValue({
      customerId: 1,
      hasOwnList: true,
      listedTeaserIds: [],
      offered: [],
    })
    renderPage()
    await userEvent.selectOptions(screen.getByLabelText('Wager Type'), 'Teaser')
    await fillCustomerAndAmount()

    expect(await screen.findByRole('option', { name: 'No teasers are offered to this customer' })).toBeInTheDocument()
  })

  it('offers reverses, and says how many if-bets they are', async () => {
    renderPage()
    await userEvent.selectOptions(screen.getByLabelText('Wager Type'), 'Reverse')
    await fillCustomerAndAmount()

    expect(screen.getByText(/2 bets, each risking the amount below/)).toBeInTheDocument()
    await userEvent.click(screen.getByLabelText('Continue on push'))
    await userEvent.click(screen.getByRole('button', { name: /^Review/ }))

    expect(useWagerDraftStore.getState()).toMatchObject({ wagerType: 'Reverse', continueOnPush: true, teaserId: null })
  })

  it('records an action reverse, which always continues on push', async () => {
    renderPage()
    await userEvent.selectOptions(screen.getByLabelText('Wager Type'), 'ActionReverse')
    await fillCustomerAndAmount()

    expect(screen.queryByLabelText('Continue on push')).not.toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: /^Review/ }))

    expect(useWagerDraftStore.getState()).toMatchObject({ wagerType: 'ActionReverse', continueOnPush: false })
  })

  it('records the teaser picked', async () => {
    renderPage()
    await userEvent.selectOptions(screen.getByLabelText('Wager Type'), 'Teaser')
    await fillCustomerAndAmount()
    await userEvent.selectOptions(await screen.findByLabelText('Teaser'), await screen.findByRole('option', { name: '6pt Football (2–3 teams)' }))
    await userEvent.click(screen.getByRole('button', { name: /^Review/ }))

    expect(navigate).toHaveBeenCalledWith('/wager/confirm')
    expect(useWagerDraftStore.getState()).toMatchObject({ wagerType: 'Teaser', teaserId: 4, continueOnPush: false })
  })

  it('asks for a teaser before going on', async () => {
    renderPage()
    await userEvent.selectOptions(screen.getByLabelText('Wager Type'), 'Teaser')
    await fillCustomerAndAmount()
    await userEvent.click(screen.getByRole('button', { name: /^Review/ }))

    expect(await screen.findByText('Choose the teaser to place.')).toBeInTheDocument()
    expect(navigate).not.toHaveBeenCalled()
  })

  it('does not tease a moneyline', async () => {
    useWagerDraftStore.setState({ items: [play(1, 'Spread'), play(2, 'MoneyLine')] })
    renderPage()
    await userEvent.selectOptions(screen.getByLabelText('Wager Type'), 'Teaser')
    await fillCustomerAndAmount()
    await userEvent.selectOptions(await screen.findByLabelText('Teaser'), await screen.findByRole('option', { name: /6pt Football/ }))
    await userEvent.click(screen.getByRole('button', { name: /^Review/ }))

    expect(await screen.findByText('Only spread and total plays can be teased.')).toBeInTheDocument()
    expect(navigate).not.toHaveBeenCalled()
  })

  it('records whether an if-bet continues on push', async () => {
    renderPage()
    await userEvent.selectOptions(screen.getByLabelText('Wager Type'), 'IfBet')
    await fillCustomerAndAmount()
    await userEvent.click(screen.getByLabelText('Continue on push'))
    await userEvent.click(screen.getByRole('button', { name: /^Review/ }))

    expect(useWagerDraftStore.getState()).toMatchObject({ wagerType: 'IfBet', teaserId: null, continueOnPush: true })
    expect(bettingApi.getCustomerTeasers).not.toHaveBeenCalled()
  })
})

describe('WagerEntryPage for a player', () => {
  beforeEach(() => {
    navigate.mockReset()
    useAuthStore.getState().login('a', 'r', null, 'player01', ['Customer'], 'Customer', [], 42)
    useWagerDraftStore.getState().clearDraft()
    useWagerDraftStore.setState({
      items: [
        { gamePeriodId: 1, homeTeam: 'Michigan', awayTeam: 'Ohio State', periodDescription: 'Full Game', itemType: 'Spread', side: 'Away', line: 3.5 },
        { gamePeriodId: 2, homeTeam: 'Michigan', awayTeam: 'Ohio State', periodDescription: '1st Half', itemType: 'Total', side: 'Over', line: 45 },
      ],
    })
    vi.mocked(bettingApi.findCustomer).mockReset()
    vi.mocked(bettingApi.getCustomerTeasers).mockReset()
    vi.mocked(bettingApi.getTeasers).mockReset()
    vi.mocked(bettingApi.getTeasers).mockResolvedValue([TEASER])
  })

  it('does not ask a player for a customer and places the bet on its own account', async () => {
    renderPage()

    expect(screen.getByRole('heading', { name: 'Place Bet' })).toBeInTheDocument()
    expect(screen.queryByLabelText('Customer (login or ID)')).not.toBeInTheDocument()
    await typeAmount('25')
    await userEvent.click(screen.getByRole('button', { name: 'Review 2 Wagers' }))

    await vi.waitFor(() => expect(navigate).toHaveBeenCalledWith('/wager/confirm'))
    // Two straights: one bet per pick, each with its own amount; no single amount.
    expect(useWagerDraftStore.getState()).toMatchObject({
      customerId: 42, customerLoginName: 'player01', riskAmount: '', stakes: { 1: '25', 2: '25' },
    })
    expect(bettingApi.findCustomer).not.toHaveBeenCalled()
  })

  it('sends a player with an empty slip back to the games', () => {
    useWagerDraftStore.getState().clearDraft()
    renderPage()

    expect(screen.getByText(/No games selected/)).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Pick a game' })).toHaveAttribute('href', '/sports')
  })

  it('names the plays the way they are bet', () => {
    renderPage()

    expect(screen.getByText('Ohio State +3.5')).toBeInTheDocument()
    expect(screen.getByText('Over 45')).toBeInTheDocument()
    expect(screen.queryByText(/Michigan Total/)).not.toBeInTheDocument()
  })

  it('offers the player the teasers offered to it', async () => {
    renderPage()
    await userEvent.selectOptions(screen.getByLabelText('Wager Type'), 'Teaser')

    expect(await screen.findByRole('option', { name: '6pt Football (2–3 teams)' })).toBeInTheDocument()
    expect(bettingApi.getTeasers).toHaveBeenCalledTimes(1)
    expect(bettingApi.getCustomerTeasers).not.toHaveBeenCalled()

    await userEvent.selectOptions(screen.getByLabelText('Teaser'), '4')
    await typeAmount('10')
    await userEvent.click(screen.getByRole('button', { name: /^Review/ }))

    await vi.waitFor(() => expect(navigate).toHaveBeenCalledWith('/wager/confirm'))
    expect(useWagerDraftStore.getState()).toMatchObject({ customerId: 42, wagerType: 'Teaser', teaserId: 4 })
  })

  it('tells a player when no teasers are offered to it', async () => {
    vi.mocked(bettingApi.getTeasers).mockResolvedValue([])
    renderPage()
    await userEvent.selectOptions(screen.getByLabelText('Wager Type'), 'Teaser')

    expect(await screen.findByRole('option', { name: 'No teasers are offered to you' })).toBeInTheDocument()
  })
})
