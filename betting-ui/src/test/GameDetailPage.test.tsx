// @vitest-environment jsdom
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest'
import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { GameDetailPage } from '@/pages/admin/GameDetailPage'
import { bettingApi } from '@/api/bettingApi'
import { useAuthStore } from '@/stores/authStore'
import type { Game } from '@/types/betting'
import { LINES, httpError, makeGame, renderAt } from './pageHelpers'

vi.mock('@/api/bettingApi', () => ({
  bettingApi: {
    getGame: vi.fn(), removePeriod: vi.fn(), addPeriod: vi.fn(),
    setSpread: vi.fn(), setMoneyLine: vi.fn(), setTotal: vi.fn(), gradeGame: vi.fn(),
  },
}))
const api = vi.mocked(bettingApi)

const GAME = makeGame({
  periods: [
    { id: 70, periodDescription: 'Game', periodNumber: 0, lines: LINES },
    { id: 71, periodDescription: '1st Half', periodNumber: 1, lines: null },
  ],
})

function signInAs(roles: string[], permissions: string[] = []): void {
  useAuthStore.getState().login('t', 'r', null, 'staff', roles, 'Employee', permissions)
}

function renderGame(game: Game | Error = GAME, at = '/admin/games/7'): ReturnType<typeof renderAt> {
  if (game instanceof Error) api.getGame.mockRejectedValue(game)
  else api.getGame.mockResolvedValue(game)
  return renderAt(<GameDetailPage />, { path: '/admin/games/:gameId', at })
}

async function periodCard(name: string): Promise<HTMLElement> {
  return (await screen.findByRole('heading', { name, level: 3 })).parentElement!.parentElement!
}

beforeEach(() => {
  vi.resetAllMocks()
  signInAs(['LinesManager'])
  api.removePeriod.mockResolvedValue()
  api.addPeriod.mockResolvedValue({ id: 72, periodDescription: '2nd Half', periodNumber: 2, lines: null })
  api.setSpread.mockResolvedValue()
  api.setMoneyLine.mockResolvedValue()
  api.setTotal.mockResolvedValue()
})

afterEach(() => vi.restoreAllMocks())

describe('GameDetailPage', () => {
  it('shows the game header and each period with its lines', async () => {
    renderGame()

    expect(await screen.findByRole('heading', { name: 'Chiefs @ Bills', level: 1 })).toBeInTheDocument()
    expect(screen.getByText(/Football ·.*· Rot #501/)).toBeInTheDocument()
    const game = await periodCard('Game')
    expect(within(game).getByText('-3 (-110)')).toBeInTheDocument()
    expect(within(game).getByText('Bills: -150 / Chiefs: +130')).toBeInTheDocument()
    expect(within(game).getByText('O/U 47.5 (O: -105 / U: -115)')).toBeInTheDocument()
    expect(within(await periodCard('1st Half')).getAllByText('—')).toHaveLength(3)
  })

  it('shows loading first, then "not found" for a 404', async () => {
    renderGame(httpError(404))

    expect(screen.getByText('Loading…')).toBeInTheDocument()
    expect(await screen.findByText('Game not found.')).toBeInTheDocument()
  })

  it('says the game could not be loaded when the service fails', async () => {
    renderGame(httpError(500))

    expect(await screen.findByText('Could not load the game.')).toBeInTheDocument()
    expect(screen.queryByText('Game not found.')).not.toBeInTheDocument()
  })

  it('does not ask for a game whose id is not a number', async () => {
    renderGame(GAME, '/admin/games/abc')

    expect(await screen.findByText('Game not found.')).toBeInTheDocument()
    expect(api.getGame).not.toHaveBeenCalled()
  })

  it('goes back to the games list', async () => {
    renderGame()
    await userEvent.click(await screen.findByRole('button', { name: '← Back to Games' }))
    expect(screen.getByTestId('location')).toHaveTextContent('/admin/games')
  })

  it('says when a game has no periods, and offers no grading then', async () => {
    renderGame(makeGame({ periods: [], rotationNumber: null }))

    expect(await screen.findByText('No periods configured.')).toBeInTheDocument()
    expect(screen.queryByText(/Rot #/)).not.toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: /grade/i })).not.toBeInTheDocument()
  })

  describe('read-only views', () => {
    it('shows lines without editors to someone who cannot set lines (grader)', async () => {
      signInAs(['Grader'], ['Wagers.Grade'])
      renderGame()

      const game = await periodCard('Game')
      expect(within(game).getByText('H: -150 / A: +130')).toBeInTheDocument()
      expect(within(game).getByText('47.5 (O: -105 / U: -115)')).toBeInTheDocument()
      expect(within(game).queryByRole('button', { name: 'Edit' })).not.toBeInTheDocument()
      expect(screen.queryByRole('button', { name: '+ Add Period' })).not.toBeInTheDocument()
      expect(screen.queryByRole('button', { name: 'Remove' })).not.toBeInTheDocument()
    })

    it('shows blanks for periods without lines in the read-only view', async () => {
      signInAs(['Grader'], ['Wagers.Grade'])
      renderGame()

      expect(within(await periodCard('1st Half')).getAllByText('—')).toHaveLength(3)
    })

    it('lets a lines maker set lines but not change periods', async () => {
      signInAs(['LinesMaker'], ['Lines.Write'])
      renderGame()

      expect(within(await periodCard('Game')).getAllByRole('button', { name: 'Edit' })).toHaveLength(3)
      expect(screen.queryByRole('button', { name: '+ Add Period' })).not.toBeInTheDocument()
    })

    it.each(['Final', 'Cancelled'] as const)('locks lines and periods on a %s game and offers no grading', async (status) => {
      renderGame({ ...GAME, status })

      const game = await periodCard('Game')
      expect(within(game).queryByRole('button', { name: 'Edit' })).not.toBeInTheDocument()
      expect(screen.queryByRole('button', { name: '+ Add Period' })).not.toBeInTheDocument()
      expect(screen.queryByRole('button', { name: /grade/i })).not.toBeInTheDocument()
    })
  })

  describe('line editors', () => {
    it('saves a spread and refreshes the game', async () => {
      renderGame()
      const game = await periodCard('Game')
      await userEvent.click(within(game).getAllByRole('button', { name: 'Edit' })[0])

      expect(within(game).getByLabelText('Spread')).toHaveValue('-3')
      await userEvent.clear(within(game).getByLabelText('Spread'))
      await userEvent.type(within(game).getByLabelText('Spread'), '-3.5')
      await userEvent.click(within(game).getByRole('button', { name: 'Save' }))

      await waitFor(() => expect(api.setSpread).toHaveBeenCalledWith(70, { spread: -3.5, juice: -110 }))
      await waitFor(() => expect(within(game).queryByLabelText('Spread')).not.toBeInTheDocument())
      expect(api.getGame).toHaveBeenCalledTimes(2)
    })

    it('rejects a spread that is not in half points without saving', async () => {
      renderGame()
      const game = await periodCard('Game')
      await userEvent.click(within(game).getAllByRole('button', { name: 'Edit' })[0])
      await userEvent.clear(within(game).getByLabelText('Spread'))
      await userEvent.type(within(game).getByLabelText('Spread'), '-3.25')
      await userEvent.click(within(game).getByRole('button', { name: 'Save' }))

      expect(await within(game).findByRole('alert')).toHaveTextContent('Spreads move in half points')
      expect(api.setSpread).not.toHaveBeenCalled()
    })

    it('keeps the spread editor open with the reason when the save is refused', async () => {
      api.setSpread.mockRejectedValue(httpError(409, { title: 'Lines are closed.' }))
      renderGame()
      const game = await periodCard('Game')
      await userEvent.click(within(game).getAllByRole('button', { name: 'Edit' })[0])
      await userEvent.click(within(game).getByRole('button', { name: 'Save' }))

      expect(await within(game).findByRole('alert')).toHaveTextContent('Lines are closed.')
      expect(within(game).getByLabelText('Spread')).toBeInTheDocument()
    })

    it('cancels a spread edit', async () => {
      renderGame()
      const game = await periodCard('Game')
      await userEvent.click(within(game).getAllByRole('button', { name: 'Edit' })[0])
      await userEvent.click(within(game).getByRole('button', { name: 'Cancel' }))

      expect(within(game).queryByLabelText('Spread')).not.toBeInTheDocument()
    })

    it('starts the spread editor of a period without lines at a pick-em -110', async () => {
      renderGame()
      const half = await periodCard('1st Half')
      await userEvent.click(within(half).getAllByRole('button', { name: 'Edit' })[0])

      expect(within(half).getByLabelText('Spread')).toHaveValue('0')
      expect(within(half).getByLabelText('Spread juice')).toHaveValue('-110')
      await userEvent.click(within(half).getByRole('button', { name: 'Save' }))
      await waitFor(() => expect(api.setSpread).toHaveBeenCalledWith(71, { spread: 0, juice: -110 }))
    })

    it('saves a money line', async () => {
      renderGame()
      const game = await periodCard('Game')
      await userEvent.click(within(game).getAllByRole('button', { name: 'Edit' })[1])

      await userEvent.clear(within(game).getByLabelText('Chiefs money line'))
      await userEvent.type(within(game).getByLabelText('Chiefs money line'), '140')
      await userEvent.click(within(game).getByRole('button', { name: 'Save' }))

      await waitFor(() => expect(api.setMoneyLine).toHaveBeenCalledWith(70, { homeMoneyLine: -150, awayMoneyLine: 140 }))
      await waitFor(() => expect(within(game).queryByLabelText('Chiefs money line')).not.toBeInTheDocument())
    })

    it('rejects a money line between -100 and +100', async () => {
      renderGame()
      const game = await periodCard('Game')
      await userEvent.click(within(game).getAllByRole('button', { name: 'Edit' })[1])
      await userEvent.clear(within(game).getByLabelText('Bills money line'))
      await userEvent.type(within(game).getByLabelText('Bills money line'), '50')
      await userEvent.click(within(game).getByRole('button', { name: 'Save' }))

      expect(await within(game).findByRole('alert')).toHaveTextContent('Prices are +100 or more, or -100 or less')
      expect(api.setMoneyLine).not.toHaveBeenCalled()
    })

    it('shows why a money line was refused, and can be cancelled', async () => {
      api.setMoneyLine.mockRejectedValue(new Error('offline'))
      renderGame()
      const half = await periodCard('1st Half')
      await userEvent.click(within(half).getAllByRole('button', { name: 'Edit' })[1])
      expect(within(half).getByLabelText('Bills money line')).toHaveValue('-110')
      await userEvent.click(within(half).getByRole('button', { name: 'Save' }))

      expect(await within(half).findByRole('alert')).toHaveTextContent('The line was not saved.')
      await userEvent.click(within(half).getByRole('button', { name: 'Cancel' }))
      expect(within(half).queryByLabelText('Bills money line')).not.toBeInTheDocument()
    })

    it('saves a total', async () => {
      renderGame()
      const game = await periodCard('Game')
      await userEvent.click(within(game).getAllByRole('button', { name: 'Edit' })[2])

      await userEvent.clear(within(game).getByLabelText('Total'))
      await userEvent.type(within(game).getByLabelText('Total'), '48')
      await userEvent.click(within(game).getByRole('button', { name: 'Save' }))

      await waitFor(() => expect(api.setTotal).toHaveBeenCalledWith(70, { total: 48, overJuice: -105, underJuice: -115 }))
      await waitFor(() => expect(within(game).queryByLabelText('Total')).not.toBeInTheDocument())
    })

    it('rejects a total of zero', async () => {
      renderGame()
      const half = await periodCard('1st Half')
      await userEvent.click(within(half).getAllByRole('button', { name: 'Edit' })[2])
      expect(within(half).getByLabelText('Over juice')).toHaveValue('-110')
      await userEvent.click(within(half).getByRole('button', { name: 'Save' }))

      expect(await within(half).findByRole('alert')).toHaveTextContent('Totals are above 0')
      expect(api.setTotal).not.toHaveBeenCalled()
    })

    it('shows why a total was refused, and can be cancelled', async () => {
      api.setTotal.mockRejectedValue(httpError(403))
      renderGame()
      const game = await periodCard('Game')
      await userEvent.click(within(game).getAllByRole('button', { name: 'Edit' })[2])
      await userEvent.click(within(game).getByRole('button', { name: 'Save' }))

      expect(await within(game).findByRole('alert')).toHaveTextContent('You are not allowed to make this change.')
      await userEvent.click(within(game).getByRole('button', { name: 'Cancel' }))
      expect(within(game).queryByLabelText('Total')).not.toBeInTheDocument()
    })
  })

  describe('periods', () => {
    it('adds a period and refreshes the game', async () => {
      renderGame()
      await userEvent.click(await screen.findByRole('button', { name: '+ Add Period' }))

      await userEvent.type(screen.getByLabelText('Description'), '2nd Half')
      await userEvent.clear(screen.getByLabelText('Period Number'))
      await userEvent.type(screen.getByLabelText('Period Number'), '2')
      await userEvent.click(screen.getByRole('button', { name: 'Add Period' }))

      await waitFor(() => expect(api.addPeriod).toHaveBeenCalledWith(7, { periodDescription: '2nd Half', periodNumber: 2 }))
      await waitFor(() => expect(screen.queryByRole('heading', { name: 'Add Period' })).not.toBeInTheDocument())
      expect(api.getGame).toHaveBeenCalledTimes(2)
    })

    it('requires a description', async () => {
      renderGame()
      await userEvent.click(await screen.findByRole('button', { name: '+ Add Period' }))
      await userEvent.click(screen.getByRole('button', { name: 'Add Period' }))

      expect(await screen.findByText('Description required')).toBeInTheDocument()
      expect(api.addPeriod).not.toHaveBeenCalled()
    })

    it('keeps the modal open with the reason when the period is refused', async () => {
      api.addPeriod.mockRejectedValue(httpError(409, { title: 'That period number is taken.' }))
      renderGame()
      await userEvent.click(await screen.findByRole('button', { name: '+ Add Period' }))
      await userEvent.type(screen.getByLabelText('Description'), '1st Half')
      await userEvent.click(screen.getByRole('button', { name: 'Add Period' }))

      expect(await screen.findByRole('alert')).toHaveTextContent('That period number is taken.')
      expect(screen.getByRole('heading', { name: 'Add Period' })).toBeInTheDocument()
    })

    it('closes the add-period modal with Cancel', async () => {
      renderGame()
      await userEvent.click(await screen.findByRole('button', { name: '+ Add Period' }))
      await userEvent.click(screen.getByRole('button', { name: 'Cancel' }))

      expect(screen.queryByRole('heading', { name: 'Add Period' })).not.toBeInTheDocument()
    })

    it('removes a period only once confirmed', async () => {
      const confirm = vi.spyOn(window, 'confirm').mockReturnValueOnce(false).mockReturnValueOnce(true)
      renderGame()
      const half = await periodCard('1st Half')

      await userEvent.click(within(half).getByRole('button', { name: 'Remove' }))
      expect(api.removePeriod).not.toHaveBeenCalled()

      await userEvent.click(within(half).getByRole('button', { name: 'Remove' }))
      await waitFor(() => expect(api.removePeriod).toHaveBeenCalledWith(7, 71))
      expect(confirm).toHaveBeenLastCalledWith('Remove period "1st Half"?')
    })

    it('shows why a period could not be removed', async () => {
      vi.spyOn(window, 'confirm').mockReturnValue(true)
      api.removePeriod.mockRejectedValue(httpError(409, { title: 'The period has wagers.' }))
      renderGame()

      await userEvent.click(within(await periodCard('Game')).getByRole('button', { name: 'Remove' }))

      expect(await screen.findByRole('alert')).toHaveTextContent('The period has wagers.')
    })
  })

  it('offers grading to a lines manager on an open game with periods', async () => {
    renderGame({ ...GAME, status: 'InProgress' })

    await screen.findByRole('heading', { name: 'Chiefs @ Bills', level: 1 })
    expect(screen.getByRole('button', { name: /grade/i })).toBeInTheDocument()
  })
})
