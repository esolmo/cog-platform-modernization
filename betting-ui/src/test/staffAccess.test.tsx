// @vitest-environment jsdom
import { describe, it, expect, beforeEach, vi } from 'vitest'
import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router-dom'
import { MainLayout } from '@/components/layout/MainLayout'
import { PendingWagersPage } from '@/pages/PendingWagersPage'
import { bettingApi } from '@/api/bettingApi'
import { bettingAccess, type AccessSubject } from '@/lib/access'
import { useAuthStore } from '@/stores/authStore'

/** Staff logins with the permissions auth-service gives their role. */
const STAFF: Record<string, string[]> = {
  LinesMaker: ['Lines.Read', 'Lines.Write', 'Lines.Shade', 'Wagers.Read'],
  ReadOnly: ['Wagers.Read', 'Lines.Read', 'Accounts.Read', 'Agents.Read', 'Reports.View'],
  TicketWriter: ['Wagers.Create', 'Wagers.Read', 'Lines.Read', 'Accounts.Read'],
  Cashier: ['Accounts.Read', 'Accounts.Deposit', 'Accounts.Withdraw'],
  SuperAdmin: ['Wagers.Create', 'Wagers.Read', 'Wagers.Cancel', 'Wagers.Grade', 'Lines.Read', 'Lines.Write', 'Lines.Shade'],
}

const staff = (role: string): AccessSubject => ({ roles: [role], permissions: STAFF[role] ?? [], userType: 'Employee' })

function signInAs(role: string): void {
  useAuthStore.getState().login('token', 'refresh', null, `${role.toLowerCase()}1`, [role], 'Employee', STAFF[role] ?? [])
}

describe('bettingAccess', () => {
  it('a lines maker sets lines and shades, but neither sets up nor grades games', () => {
    const access = bettingAccess(staff('LinesMaker'))

    expect(access.canSetLines).toBe(true)
    expect(access.canShade).toBe(true)
    expect(access.canManageGames).toBe(false)
    expect(access.canGradeGames).toBe(false)
    expect(access.canSeeLinesManager).toBe(true)
  })

  it('wager reviewers pick the agent to review', () => {
    for (const role of ['ReadOnly', 'TicketWriter', 'LinesMaker']) {
      const access = bettingAccess(staff(role))
      expect(access.canReviewWagers).toBe(true)
      expect(access.picksAgentToReview).toBe(true)
    }
  })

  it('agents review their own tree without picking', () => {
    const access = bettingAccess({ roles: ['Agent'], permissions: ['Wagers.Read'], userType: 'Agent' })

    expect(access.canReviewWagers).toBe(true)
    expect(access.picksAgentToReview).toBe(false)
  })

  it('super admins grade games', () => {
    expect(bettingAccess(staff('SuperAdmin')).canGradeGames).toBe(true)
  })

  it('staff without betting permissions get nothing', () => {
    const access = bettingAccess(staff('Cashier'))

    expect(access.canReviewWagers || access.canShade || access.canSeeLinesManager).toBe(false)
  })

  it('an employee holding an agent role is no staff and no agent', () => {
    const access = bettingAccess({ roles: ['MasterAgent'], permissions: ['Lines.Shade', 'Wagers.Read'], userType: 'Employee' })

    expect(access.canReviewWagers).toBe(false)
    expect(access.canSetLines).toBe(false)
    expect(access.canShade).toBe(false)
  })
})

describe('staff navigation', () => {
  beforeEach(() => useAuthStore.getState().logout())

  it('a lines maker gets Games Manager and Line Shades, not Sport Types', () => {
    signInAs('LinesMaker')
    render(<MemoryRouter><MainLayout /></MemoryRouter>)

    expect(screen.getByRole('link', { name: 'Games Manager' })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Line Shades' })).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'Sport Types' })).not.toBeInTheDocument()
  })

  it('read-only staff review pending wagers, and set nothing', () => {
    signInAs('ReadOnly')
    render(<MemoryRouter><MainLayout /></MemoryRouter>)

    expect(screen.getByRole('link', { name: 'Pending Wagers' })).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'Games Manager' })).not.toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'Line Shades' })).not.toBeInTheDocument()
  })
})

describe('PendingWagersPage for reviewers', () => {
  beforeEach(() => useAuthStore.getState().logout())

  it('asks for the agent, then lists its pending wagers', async () => {
    signInAs('ReadOnly')
    const spy = vi.spyOn(bettingApi, 'getPendingWagers').mockResolvedValue({
      items: [], totalCount: 0, page: 1, pageSize: 50, totalPages: 0, hasPrevious: false, hasNext: false,
    } as never)
    render(
      <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
        <PendingWagersPage />
      </QueryClientProvider>,
    )

    expect(screen.getByText('Enter the agent whose pending wagers to review.')).toBeInTheDocument()
    expect(spy).not.toHaveBeenCalled()

    await userEvent.type(screen.getByLabelText('Agent ID'), '42')

    await waitFor(() => expect(spy).toHaveBeenCalledWith(42))
    expect(await screen.findByText('No pending wagers.')).toBeInTheDocument()
  })
})
