'use strict'

import { describe, it, expect, vi, beforeEach } from 'vitest'
import { render, screen, fireEvent, waitFor } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import axios from 'axios'
import { LoginPage } from '../LoginPage'
import { useAuthStore } from '@/stores/authStore'

vi.mock('axios')
const mockedAxios = vi.mocked(axios, true)

const mockNavigate = vi.fn()
vi.mock('react-router-dom', async () => {
  const actual = await vi.importActual<typeof import('react-router-dom')>('react-router-dom')
  return { ...actual, useNavigate: () => mockNavigate }
})

function renderPage() {
  return render(
    <MemoryRouter>
      <LoginPage />
    </MemoryRouter>
  )
}

describe('LoginPage', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    useAuthStore.setState({ accessToken: null, loginName: null, customerId: null })
  })

  it('renders username and password fields', () => {
    renderPage()
    expect(screen.getByLabelText(/username/i)).toBeInTheDocument()
    expect(screen.getByLabelText(/password/i)).toBeInTheDocument()
  })

  it('navigates to /casino on successful login', async () => {
    mockedAxios.post = vi.fn().mockResolvedValueOnce({
      data: { accessToken: 'tok', loginName: 'alice', domainEntityId: 42 },
    })

    renderPage()
    fireEvent.change(screen.getByLabelText(/username/i), { target: { value: 'alice' } })
    fireEvent.change(screen.getByLabelText(/password/i), { target: { value: 'pw' } })
    fireEvent.click(screen.getByRole('button', { name: /sign in/i }))

    await waitFor(() => expect(mockNavigate).toHaveBeenCalledWith('/casino', { replace: true }))
    expect(mockedAxios.post).toHaveBeenCalledWith('/api/auth/login', { loginName: 'alice', password: 'pw' })
    expect(useAuthStore.getState().loginName).toBe('alice')
    expect(useAuthStore.getState().customerId).toBe('42')
  })

  it('shows error on failed login', async () => {
    const err = Object.assign(new Error('Unauthorized'), {
      isAxiosError: true,
      response: { data: { title: 'Authentication failed', detail: 'Invalid credentials' }, status: 401 },
    })
    mockedAxios.post = vi.fn().mockRejectedValueOnce(err)
    mockedAxios.isAxiosError = vi.fn().mockReturnValue(true) as unknown as typeof mockedAxios.isAxiosError

    renderPage()
    fireEvent.change(screen.getByLabelText(/username/i), { target: { value: 'bad' } })
    fireEvent.change(screen.getByLabelText(/password/i), { target: { value: 'wrong' } })
    fireEvent.click(screen.getByRole('button', { name: /sign in/i }))

    await waitFor(() => expect(screen.getByText('Invalid credentials')).toBeInTheDocument())
  })

  async function signIn(): Promise<void> {
    renderPage()
    fireEvent.change(screen.getByLabelText(/username/i), { target: { value: 'player01' } })
    fireEvent.change(screen.getByLabelText(/password/i), { target: { value: 'secret' } })
    fireEvent.click(screen.getByRole('button', { name: /sign in/i }))
  }

  it('falls back to a generic message when the refusal has no detail', async () => {
    mockedAxios.post = vi.fn().mockRejectedValueOnce(Object.assign(new Error('Bad Gateway'), { response: { status: 502 } }))
    mockedAxios.isAxiosError = vi.fn().mockReturnValue(true) as unknown as typeof mockedAxios.isAxiosError

    await signIn()

    expect(await screen.findByText('Login failed. Check your credentials.')).toBeInTheDocument()
    expect(useAuthStore.getState().accessToken).toBeNull()
  })

  it('says something unexpected happened for a non-HTTP failure', async () => {
    mockedAxios.post = vi.fn().mockRejectedValueOnce(new TypeError('boom'))
    mockedAxios.isAxiosError = vi.fn().mockReturnValue(false) as unknown as typeof mockedAxios.isAxiosError

    await signIn()

    expect(await screen.findByText('An unexpected error occurred.')).toBeInTheDocument()
  })

  it('stores an empty customer id when the login has none', async () => {
    mockedAxios.post = vi.fn().mockResolvedValueOnce({ data: { accessToken: 't', loginName: 'staff1' } })

    await signIn()

    await waitFor(() => expect(mockNavigate).toHaveBeenCalledWith('/casino', { replace: true }))
    expect(useAuthStore.getState()).toMatchObject({ accessToken: 't', loginName: 'staff1', customerId: '' })
  })

  it('disables the button while signing in', async () => {
    let finish!: (value: unknown) => void
    mockedAxios.post = vi.fn().mockReturnValueOnce(new Promise((resolve) => { finish = resolve }))

    await signIn()

    expect(screen.getByRole('button', { name: /signing in/i })).toBeDisabled()
    finish({ data: { accessToken: 't', loginName: 'p', domainEntityId: 7 } })
    await waitFor(() => expect(useAuthStore.getState().customerId).toBe('7'))
  })
})
