// @vitest-environment jsdom
import { describe, it, expect, beforeEach } from 'vitest'
import { render, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { MainLayout } from '@/components/layout/MainLayout'
import { useAuthStore } from '@/stores/authStore'

function renderAs(roles: string[]): void {
  useAuthStore.getState().login('token', 'refresh', 5, 'someone', roles)
  render(
    <MemoryRouter>
      <MainLayout />
    </MemoryRouter>,
  )
}

describe('MainLayout navigation', () => {
  beforeEach(() => useAuthStore.getState().logout())

  it('gives a ticket writer the sports to take wagers from, but no agent wager list', () => {
    renderAs(['TicketWriter'])

    expect(screen.getByRole('link', { name: 'Sports' })).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'Pending Wagers' })).not.toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'Games Manager' })).not.toBeInTheDocument()
  })

  it.each(['Agent', 'MasterAgent', 'SubAgent', 'Admin'])('lists pending wagers for %s', (role) => {
    renderAs([role])

    expect(screen.getByRole('link', { name: 'Pending Wagers' })).toBeInTheDocument()
  })

  it.each(['MasterAgent', 'Agent', 'LinesManager', 'Admin'])('offers line shades to %s', (role) => {
    renderAs([role])

    expect(screen.getByRole('link', { name: 'Line Shades' })).toBeInTheDocument()
  })

  it.each(['SubAgent', 'TicketWriter'])('offers no line shades to %s', (role) => {
    renderAs([role])

    expect(screen.queryByRole('link', { name: 'Line Shades' })).not.toBeInTheDocument()
  })

  it('gives lines managers the games manager', () => {
    renderAs(['LinesManager'])

    expect(screen.getByRole('link', { name: 'Games Manager' })).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'Pending Wagers' })).not.toBeInTheDocument()
  })
})
