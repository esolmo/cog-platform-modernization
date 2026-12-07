// @vitest-environment jsdom
import { describe, it, expect, vi, beforeEach } from 'vitest'
import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { AxiosError, AxiosHeaders } from 'axios'
import { GradeGamePanel } from '@/components/admin/GradeGamePanel'
import { toPeriodScores } from '@/lib/gradeGame'
import { bettingApi } from '@/api/bettingApi'
import type { Game } from '@/types/betting'

vi.mock('@/api/bettingApi', () => ({
  bettingApi: { gradeGame: vi.fn() },
}))
const gradeGame = vi.mocked(bettingApi.gradeGame)

const game: Game = {
  id: 7, sportTypeId: 1, sportName: 'NFL', homeTeam: 'Bills', awayTeam: 'Chiefs',
  gameDate: '2026-12-09T18:00:00Z', status: 'InProgress', rotationNumber: '501',
  periods: [
    { id: 70, periodDescription: 'Game', periodNumber: 0, lines: null },
    { id: 71, periodDescription: '1st Half', periodNumber: 1, lines: null },
  ],
}

function renderPanel(onGraded = vi.fn()) {
  const client = new QueryClient({ defaultOptions: { mutations: { retry: false } } })
  render(<QueryClientProvider client={client}><GradeGamePanel game={game} onGraded={onGraded} /></QueryClientProvider>)
  return onGraded
}

beforeEach(() => vi.resetAllMocks())

describe('toPeriodScores', () => {
  it('sends scored and no-action periods, skips blank ones', () => {
    expect(toPeriodScores({
      70: { home: '24', away: '17', noAction: false },
      71: { home: '', away: '', noAction: false },
      72: { home: '', away: '', noAction: true },
    })).toEqual([
      { periodId: 70, homeScore: 24, awayScore: 17, noAction: false },
      { periodId: 72, noAction: true },
    ])
  })

  it.each([
    [{ 70: { home: '24', away: '', noAction: false } }],
    [{ 70: { home: '-1', away: '3', noAction: false } }],
    [{ 70: { home: '2.5', away: '3', noAction: false } }],
  ])('refuses incomplete or invalid scores', (entries) => {
    expect(toPeriodScores(entries)).toBe('Scores must be whole numbers, both teams, 0 or more.')
  })

  it('needs at least one period', () => {
    expect(toPeriodScores({ 70: { home: '', away: '', noAction: false } })).toBe('Enter the final score of at least one period.')
  })
})

describe('GradeGamePanel', () => {
  it('asks for confirmation, then grades and reports the settlement', async () => {
    gradeGame.mockResolvedValue({
      gameId: 7, wagersGraded: 5, wagersWon: 2, wagersLost: 2, wagersPushed: 0, wagersNoAction: 1,
      totalPayout: 381.82, ledgerSettlementFailures: 0,
    })
    const onGraded = renderPanel()

    await userEvent.type(screen.getByLabelText('Game Chiefs score'), '17')
    await userEvent.type(screen.getByLabelText('Game Bills score'), '24')
    await userEvent.click(screen.getAllByLabelText('No action')[1])
    await userEvent.click(screen.getByRole('button', { name: 'Grade game' }))
    expect(gradeGame).not.toHaveBeenCalled()

    await userEvent.click(screen.getByRole('button', { name: 'Confirm: grade and settle all wagers' }))

    expect(gradeGame).toHaveBeenCalledWith(7, { periodScores: [
      { periodId: 70, homeScore: 24, awayScore: 17, noAction: false },
      { periodId: 71, noAction: true },
    ] })
    expect(await screen.findByRole('status')).toHaveTextContent(
      'Graded: 5 wagers — 2 won, 2 lost, 0 pushed, 1 no action; $381.82 paid.')
    expect(onGraded).toHaveBeenCalled()
  })

  it("shows the service's reason when grading is refused", async () => {
    gradeGame.mockRejectedValue(new AxiosError('failed', '422', undefined, undefined, {
      status: 422, statusText: '', headers: {}, config: { headers: new AxiosHeaders() },
      data: { title: 'Periods with pending wagers have no score: 71' },
    }))
    renderPanel()

    await userEvent.type(screen.getByLabelText('Game Chiefs score'), '17')
    await userEvent.type(screen.getByLabelText('Game Bills score'), '24')
    await userEvent.click(screen.getByRole('button', { name: 'Grade game' }))
    await userEvent.click(screen.getByRole('button', { name: 'Confirm: grade and settle all wagers' }))

    expect(await screen.findByText('Periods with pending wagers have no score: 71')).toBeInTheDocument()
  })

  it('will not send an incomplete score', async () => {
    renderPanel()

    await userEvent.type(screen.getByLabelText('Game Bills score'), '24')
    await userEvent.click(screen.getByRole('button', { name: 'Grade game' }))

    expect(screen.getByText('Scores must be whole numbers, both teams, 0 or more.')).toBeInTheDocument()
    expect(gradeGame).not.toHaveBeenCalled()
  })
})
