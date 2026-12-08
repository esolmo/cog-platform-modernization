'use strict'

import { describe, it, expect, vi, beforeEach } from 'vitest'
import { render, screen, waitFor, fireEvent } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { AxiosError, AxiosHeaders } from 'axios'
import { CasinoLobbyPage } from '../CasinoLobbyPage'
import { casinoApi } from '@/api/casinoApi'
import type { CasinoSession, CasinoBalance, TransferOutcome, TransferResult } from '@/types/casino'

function makeClient(): QueryClient {
  // retryDelay 0: the page's own retry policy (no retry on 404, two otherwise) runs without waiting.
  return new QueryClient({ defaultOptions: { queries: { retry: false, retryDelay: 0 }, mutations: { retry: false } } })
}

function renderPage(client: QueryClient = makeClient()) {
  return render(
    <QueryClientProvider client={client}>
      <MemoryRouter initialEntries={['/casino']}>
        <Routes>
          <Route path="/casino" element={<CasinoLobbyPage />} />
          <Route path="/setup" element={<p>setup page</p>} />
        </Routes>
      </MemoryRouter>
    </QueryClientProvider>
  )
}

function refused(status: number, data: unknown = {}): AxiosError {
  const headers = new AxiosHeaders()
  return new AxiosError('Request failed', 'ERR_BAD_REQUEST', { headers }, null, {
    status, statusText: '', headers, config: { headers }, data,
  })
}

const mockSession: CasinoSession = {
  customerId: 'C1',
  nickname: 'Alice',
  lobbyUrl: 'https://casino.example.com/lobby?token=abc',
  casinoBalance: 250.0,
  bonusBalance: 50.0,
  playthrough: 0,
}

const mockBalance: CasinoBalance = {
  availableBalance: 1000.0,
  casinoBalance: 250.0,
  bonusBalance: 50.0,
}

const transferred: TransferResult = { success: true, availableBalance: 900, casinoBalance: 350 }
const completed = (result: TransferResult): TransferOutcome => ({ status: 'completed', result })

function loaded(session: CasinoSession = mockSession): void {
  vi.spyOn(casinoApi, 'getSession').mockResolvedValue(session)
  vi.spyOn(casinoApi, 'getBalance').mockResolvedValue(mockBalance)
}

async function openTransfer(name: 'Deposit to Casino' | 'Withdraw from Casino'): Promise<void> {
  await userEvent.click(await screen.findByRole('button', { name }))
  expect(screen.getByRole('heading', { name: name === 'Deposit to Casino' ? 'Deposit to Casino' : 'Withdraw from Casino' })).toBeInTheDocument()
}

async function submitAmount(value: string, action: 'Deposit' | 'Withdraw'): Promise<void> {
  const input = screen.getByLabelText('Amount (USD)')
  await userEvent.clear(input)
  if (value) await userEvent.type(input, value)
  // fireEvent.submit: the amount checks under test are the page's own, not the browser's.
  fireEvent.submit(screen.getByRole('button', { name: action }).closest('form')!)
}

describe('CasinoLobbyPage', () => {
  beforeEach(() => vi.restoreAllMocks())

  it('renders balance cards when session and balance load', async () => {
    loaded()
    renderPage()

    await waitFor(() => expect(screen.getByText('Welcome, Alice')).toBeInTheDocument())
    await waitFor(() => expect(screen.getByText('$250.00')).toBeInTheDocument())
    expect(screen.getByText('$1000.00')).toBeInTheDocument()
    expect(screen.getByText('$50.00')).toBeInTheDocument()
    expect(screen.getByText('Playthrough: No requirement')).toBeInTheDocument()
  })

  it('shows the playthrough still owed', async () => {
    loaded({ ...mockSession, playthrough: 125.5 })
    renderPage()
    expect(await screen.findByText('Playthrough: $125.50 remaining')).toBeInTheDocument()
  })

  it('renders Play Now link with lobby URL', async () => {
    loaded()
    renderPage()

    const link = (await screen.findByRole('link', { name: /play now/i })) as HTMLAnchorElement
    expect(link.href).toBe('https://casino.example.com/lobby?token=abc')
    expect(link.target).toBe('_blank')
    expect(link.rel).toContain('noopener')
  })

  it('sends an unregistered player to setup, without retrying', async () => {
    const getSession = vi.spyOn(casinoApi, 'getSession').mockRejectedValue(refused(404, { error: 'Not registered' }))
    const getBalance = vi.spyOn(casinoApi, 'getBalance')
    renderPage()

    expect(await screen.findByText('setup page')).toBeInTheDocument()
    expect(getSession).toHaveBeenCalledTimes(1)
    expect(getBalance).not.toHaveBeenCalled()
  })

  it('retries a failed session twice, then says it could not load', async () => {
    const getSession = vi.spyOn(casinoApi, 'getSession').mockRejectedValue(refused(500))
    renderPage()

    expect(await screen.findByText('Failed to load session. Please refresh the page.')).toBeInTheDocument()
    expect(getSession).toHaveBeenCalledTimes(3)
    expect(screen.queryByRole('button', { name: 'Deposit to Casino' })).not.toBeInTheDocument()
  })

  it('says it could not load when the service cannot be reached', async () => {
    vi.spyOn(casinoApi, 'getSession').mockRejectedValue(new Error('Network Error'))
    renderPage()
    expect(await screen.findByText('Failed to load session. Please refresh the page.')).toBeInTheDocument()
  })

  it('shows a loading skeleton, and no actions, until the session arrives', () => {
    vi.spyOn(casinoApi, 'getSession').mockReturnValue(new Promise(() => {}))
    const { container } = renderPage()
    expect(container.querySelectorAll('.animate-pulse')).toHaveLength(3)
    expect(screen.getByRole('heading', { name: 'Live Dealer Casino' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Deposit to Casino' })).not.toBeInTheDocument()
  })

  it('refreshes the balance on request', async () => {
    loaded()
    renderPage()
    await screen.findByText('$1000.00')
    await userEvent.click(screen.getByRole('button', { name: 'Refresh balance' }))
    await waitFor(() => expect(casinoApi.getBalance).toHaveBeenCalledTimes(2))
  })

  it('deposits, closes the dialog and reports the new balances', async () => {
    loaded()
    const deposit = vi.spyOn(casinoApi, 'deposit').mockResolvedValue(completed(transferred))
    renderPage()

    await openTransfer('Deposit to Casino')
    await submitAmount('100', 'Deposit')

    expect(await screen.findByText('Transfer complete. Casino balance: $350.00 | Available: $900.00')).toBeInTheDocument()
    expect(deposit).toHaveBeenCalledWith(100)
    expect(screen.queryByLabelText('Amount (USD)')).not.toBeInTheDocument()
  })

  it('withdraws through the withdraw endpoint', async () => {
    loaded()
    const withdraw = vi.spyOn(casinoApi, 'withdraw').mockResolvedValue(completed(transferred))
    const deposit = vi.spyOn(casinoApi, 'deposit')
    renderPage()

    await openTransfer('Withdraw from Casino')
    await submitAmount('25.50', 'Withdraw')

    await waitFor(() => expect(withdraw).toHaveBeenCalledWith(25.5))
    expect(deposit).not.toHaveBeenCalled()
  })

  it.each([['', 'empty'], ['0', 'zero'], ['-5', 'negative']])('refuses an amount that is %s (%s)', async (value) => {
    loaded()
    const deposit = vi.spyOn(casinoApi, 'deposit')
    renderPage()

    await openTransfer('Deposit to Casino')
    await submitAmount(value, 'Deposit')

    expect(await screen.findByText('Enter a valid amount greater than zero.')).toBeInTheDocument()
    expect(deposit).not.toHaveBeenCalled()
  })

  it("keeps the dialog open with the provider's reason when the transfer is declined", async () => {
    loaded()
    vi.spyOn(casinoApi, 'deposit').mockResolvedValue(completed({ ...transferred, success: false, errorMessage: 'Daily limit reached' }))
    renderPage()

    await openTransfer('Deposit to Casino')
    await submitAmount('100', 'Deposit')

    expect(await screen.findByText('Daily limit reached')).toBeInTheDocument()
    expect(screen.getByLabelText('Amount (USD)')).toBeInTheDocument()
  })

  it.each([['deposit', 'Deposit to Casino', 'Deposit'], ['withdraw', 'Withdraw from Casino', 'Withdraw']] as const)(
    'a %s still in flight closes the dialog and keeps the notice up until dismissed',
    async (kind, opener, action) => {
      loaded()
      const call = vi.spyOn(casinoApi, kind).mockResolvedValue({ status: 'pending', message: 'Still being confirmed.' })
      renderPage()

      await openTransfer(opener)
      await submitAmount('40', action)

      const notice = await screen.findByRole('status')
      expect(notice).toHaveTextContent('Still being confirmed.')
      expect(call).toHaveBeenCalledTimes(1)
      expect(screen.queryByLabelText('Amount (USD)')).not.toBeInTheDocument()
      expect(screen.queryByText(/Transfer complete/)).not.toBeInTheDocument()
      await waitFor(() => expect(casinoApi.getBalance).toHaveBeenCalledTimes(2))

      await userEvent.click(screen.getByRole('button', { name: 'Dismiss' }))
      expect(screen.queryByRole('status')).not.toBeInTheDocument()
    }
  )

  it('says the transfer failed when a decline gives no reason', async () => {
    loaded()
    vi.spyOn(casinoApi, 'deposit').mockResolvedValue(completed({ ...transferred, success: false }))
    renderPage()

    await openTransfer('Deposit to Casino')
    await submitAmount('100', 'Deposit')

    expect(await screen.findByText('Transfer failed.')).toBeInTheDocument()
  })

  it.each([
    ['the service\'s error', refused(422, { error: 'Insufficient funds', code: 'INSUFFICIENT_FUNDS' }), 'Insufficient funds'],
    ['a ProblemDetails title', refused(403, { title: 'Only customer logins can use the casino.' }), 'Only customer logins can use the casino.'],
    ['a generic message without a reason', refused(503), 'Transfer failed.'],
    ['a generic message for a network failure', new Error('Network Error'), 'Transfer failed.'],
  ])('shows %s when the transfer is refused', async (_case, error, message) => {
    loaded()
    vi.spyOn(casinoApi, 'withdraw').mockRejectedValue(error)
    renderPage()

    await openTransfer('Withdraw from Casino')
    await submitAmount('10', 'Withdraw')

    expect(await screen.findByText(message)).toBeInTheDocument()
  })

  it('shows the transfer in progress and blocks a second submit', async () => {
    loaded()
    vi.spyOn(casinoApi, 'deposit').mockReturnValue(new Promise(() => {}))
    renderPage()

    await openTransfer('Deposit to Casino')
    await submitAmount('10', 'Deposit')

    expect(await screen.findByRole('button', { name: 'Processing...' })).toBeDisabled()
  })

  it.each([['Close'], ['Cancel']])('closes the dialog with %s', async (button) => {
    loaded()
    renderPage()

    await openTransfer('Deposit to Casino')
    await userEvent.click(screen.getByRole('button', { name: button }))

    expect(screen.queryByLabelText('Amount (USD)')).not.toBeInTheDocument()
  })
})
