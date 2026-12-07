'use strict'

import { describe, it, expect, vi, beforeEach } from 'vitest'
import { render, screen, fireEvent, waitFor } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { SetupPage } from '../SetupPage'
import { AxiosError, AxiosHeaders } from 'axios'
import * as casinoApiModule from '@/api/casinoApi'

const mockNavigate = vi.fn()
vi.mock('react-router-dom', async () => {
  const actual = await vi.importActual<typeof import('react-router-dom')>('react-router-dom')
  return { ...actual, useNavigate: () => mockNavigate }
})

function renderPage() {
  return render(
    <MemoryRouter>
      <SetupPage />
    </MemoryRouter>
  )
}

function refused(status: number, data: unknown): AxiosError {
  const headers = new AxiosHeaders()
  return new AxiosError('Request failed', 'ERR_BAD_REQUEST', { headers }, null, {
    status, statusText: '', headers, config: { headers }, data,
  })
}

describe('SetupPage', () => {
  beforeEach(() => vi.clearAllMocks())

  it('renders nickname field', () => {
    renderPage()
    expect(screen.getByLabelText(/nickname/i)).toBeInTheDocument()
  })

  it('disables submit when nickname is too short', () => {
    renderPage()
    const btn = screen.getByRole('button', { name: /enter the casino/i })
    expect(btn).toBeDisabled()
    fireEvent.change(screen.getByLabelText(/nickname/i), { target: { value: 'A' } })
    expect(btn).toBeDisabled()
    fireEvent.change(screen.getByLabelText(/nickname/i), { target: { value: 'AB' } })
    expect(btn).not.toBeDisabled()
  })

  it('navigates to /casino after successful registration', async () => {
    vi.spyOn(casinoApiModule.casinoApi, 'register').mockResolvedValueOnce({
      customerId: 'C1',
      nickname: 'TestUser',
      externalPlayerId: 'ext1',
      registeredAt: '2026-01-01T00:00:00Z',
    })

    renderPage()
    fireEvent.change(screen.getByLabelText(/nickname/i), { target: { value: 'TestUser' } })
    fireEvent.click(screen.getByRole('button', { name: /enter the casino/i }))

    await waitFor(() => expect(mockNavigate).toHaveBeenCalledWith('/casino', { replace: true }))
  })

  it("shows the service's reason when registration is refused", async () => {
    vi.spyOn(casinoApiModule.casinoApi, 'register').mockRejectedValueOnce(
      refused(400, { error: 'Nickname already taken', code: 'DUPLICATE_NICKNAME' })
    )

    renderPage()
    fireEvent.change(screen.getByLabelText(/nickname/i), { target: { value: 'TakenUser' } })
    fireEvent.click(screen.getByRole('button', { name: /enter the casino/i }))

    await waitFor(() =>
      expect(screen.getByText('Nickname already taken')).toBeInTheDocument()
    )
  })

  it('shows a generic message when the failure carries no reason', async () => {
    vi.spyOn(casinoApiModule.casinoApi, 'register').mockRejectedValueOnce(new Error('Network Error'))

    renderPage()
    fireEvent.change(screen.getByLabelText(/nickname/i), { target: { value: 'Somebody' } })
    fireEvent.click(screen.getByRole('button', { name: /enter the casino/i }))

    expect(await screen.findByText('Registration failed. Please try again.')).toBeInTheDocument()
    expect(mockNavigate).not.toHaveBeenCalled()
  })

  it('trims the nickname before registering', async () => {
    const register = vi.spyOn(casinoApiModule.casinoApi, 'register').mockResolvedValueOnce({
      customerId: 'C1', nickname: 'Spaced', externalPlayerId: 'ext1', registeredAt: '2026-01-01T00:00:00Z',
    })

    renderPage()
    fireEvent.change(screen.getByLabelText(/nickname/i), { target: { value: '  Spaced  ' } })
    fireEvent.click(screen.getByRole('button', { name: /enter the casino/i }))

    await waitFor(() => expect(register).toHaveBeenCalledWith('Spaced'))
  })
})
