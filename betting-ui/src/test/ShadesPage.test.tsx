// @vitest-environment jsdom
import { describe, it, expect, vi, beforeEach } from 'vitest'
import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router-dom'
import { AxiosError, AxiosHeaders } from 'axios'
import { ShadesPage } from '@/pages/ShadesPage'
import { bettingApi } from '@/api/bettingApi'
import { useAuthStore } from '@/stores/authStore'
import type { Game, LineSet } from '@/types/betting'

vi.mock('@/api/bettingApi', () => ({
  bettingApi: {
    getSportTypes: vi.fn(), getGames: vi.fn(), getGame: vi.fn(),
    getShade: vi.fn(), getAgentLines: vi.fn(), applyShade: vi.fn(), removeShade: vi.fn(),
  },
}))

const LINES: LineSet = {
  id: 1, spread: -3, spreadJuice: -110, homeMoneyLine: -150, awayMoneyLine: 130, total: 47.5,
  overJuice: -110, underJuice: -110, offeringSpread: true, offeringMoneyLine: true, offeringTotal: true, lastModified: '',
}
const GAME: Game = {
  id: 5, sportTypeId: 1, sportName: 'Football', homeTeam: 'Bills', awayTeam: 'Chiefs', gameDate: '2026-12-08T18:00:00Z',
  status: 'Upcoming', rotationNumber: null, periods: [{ id: 11, periodDescription: 'Game', periodNumber: 0, lines: LINES }],
}

function httpError(status: number): AxiosError {
  const headers = new AxiosHeaders()
  return new AxiosError('failed', String(status), { headers }, null, {
    status, statusText: '', headers, config: { headers }, data: {},
  })
}

function renderAs(roles: string[], agentId: number): void {
  useAuthStore.getState().login('token', 'refresh', agentId, 'someone', roles)
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <QueryClientProvider client={client}>
      <MemoryRouter><ShadesPage /></MemoryRouter>
    </QueryClientProvider>,
  )
}

async function openGame(): Promise<HTMLElement> {
  await userEvent.selectOptions(screen.getByLabelText('Sport'), await screen.findByRole('option', { name: 'Football' }))
  await userEvent.selectOptions(screen.getByLabelText('Game'), await screen.findByRole('option', { name: 'Chiefs @ Bills' }))
  return screen.findByRole('form', { name: 'Shade Game' })
}

describe('ShadesPage', () => {
  beforeEach(() => {
    vi.mocked(bettingApi.getSportTypes).mockResolvedValue([{ id: 1, name: 'Football', code: 'FB' }])
    vi.mocked(bettingApi.getGames).mockResolvedValue({ items: [GAME], totalCount: 1, page: 1, pageSize: 100 } as never)
    vi.mocked(bettingApi.getGame).mockResolvedValue(GAME)
    vi.mocked(bettingApi.getShade).mockReset().mockResolvedValue(null)
    vi.mocked(bettingApi.getAgentLines).mockReset().mockResolvedValue(LINES)
    vi.mocked(bettingApi.applyShade).mockReset().mockResolvedValue()
    vi.mocked(bettingApi.removeShade).mockReset().mockResolvedValue()
  })

  it('starts an agent from its own agent id, and saves its shade', async () => {
    renderAs(['MasterAgent'], 42)
    expect(screen.getByLabelText('Agent ID')).toHaveValue('42')
    const form = await openGame()

    expect(within(form).getByText('Spread -3 · ML -150/+130 · Total 47.5', { selector: 'dd' })).toBeInTheDocument()
    expect(bettingApi.getShade).toHaveBeenCalledWith(11, 42)
    expect(bettingApi.getGames).toHaveBeenCalledWith(expect.objectContaining({ sportTypeId: 1, dateFrom: expect.any(String) }))
    await userEvent.type(within(form).getByLabelText('Game Spread'), '-0.5')
    await userEvent.type(within(form).getByLabelText('Game Home ML'), '-10')
    await userEvent.click(within(form).getByRole('button', { name: 'Save shade' }))

    expect(bettingApi.applyShade).toHaveBeenCalledWith(11, {
      agentId: 42, spreadAdjustment: -0.5, homeMoneyLineAdjustment: -10, awayMoneyLineAdjustment: null, totalAdjustment: null,
    })
  })

  it('shows and removes a saved shade', async () => {
    vi.mocked(bettingApi.getShade).mockResolvedValue({
      agentId: 42, spreadAdjustment: -0.5, homeMoneyLineAdjustment: null, awayMoneyLineAdjustment: null, totalAdjustment: null,
    })
    renderAs(['Agent'], 42)
    const form = await openGame()

    expect(within(form).getByLabelText('Game Spread')).toHaveValue('-0.5')
    await userEvent.click(within(form).getByRole('button', { name: 'Remove shade' }))
    expect(bettingApi.removeShade).toHaveBeenCalledWith(11, 42)
  })

  it('checks the entry before sending it', async () => {
    renderAs(['MasterAgent'], 42)
    const form = await openGame()
    await userEvent.type(within(form).getByLabelText('Game Spread'), '-0.25')
    await userEvent.click(within(form).getByRole('button', { name: 'Save shade' }))

    expect(within(form).getByRole('alert')).toHaveTextContent('half points')
    expect(bettingApi.applyShade).not.toHaveBeenCalled()
  })

  it('says when the agent is outside the caller\'s tree', async () => {
    vi.mocked(bettingApi.applyShade).mockRejectedValue(httpError(403))
    renderAs(['Agent'], 42)
    await userEvent.clear(screen.getByLabelText('Agent ID'))
    await userEvent.type(screen.getByLabelText('Agent ID'), '99')
    const form = await openGame()
    await userEvent.type(within(form).getByLabelText('Game Total'), '1')
    await userEvent.click(within(form).getByRole('button', { name: 'Save shade' }))

    expect(await within(form).findByRole('alert')).toHaveTextContent('You may shade only your own agent and the agents below it.')
  })

  it('leaves lines managers to pick the agent', () => {
    renderAs(['LinesManager'], 3)

    expect(screen.getByLabelText('Agent ID')).toHaveValue('')
    expect(screen.getByText('Enter the agent to shade.')).toBeInTheDocument()
  })
})
