// @vitest-environment jsdom
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest'
import { format } from 'date-fns'
import { screen, waitFor, within, fireEvent } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { GamesManagerPage } from '@/pages/admin/GamesManagerPage'
import { bettingApi } from '@/api/bettingApi'
import { useAuthStore } from '@/stores/authStore'
import type { Game, SportTypeDetail } from '@/types/betting'
import { httpError, makeGame, paged, renderAt } from './pageHelpers'

vi.mock('@/api/bettingApi', () => ({
  bettingApi: {
    getAllSportTypes: vi.fn(), getGames: vi.fn(), createGame: vi.fn(), updateGame: vi.fn(),
    updateGameStatus: vi.fn(), deleteGame: vi.fn(),
  },
}))
const api = vi.mocked(bettingApi)

const SPORTS: SportTypeDetail[] = [
  { id: 1, name: 'Football', code: 'NFL', isActive: true, displayOrder: 1 },
  { id: 2, name: 'Cricket', code: 'CRK', isActive: false, displayOrder: 2 },
]
const UPCOMING = makeGame({ id: 7 })
const LIVE = makeGame({ id: 8, homeTeam: 'Jets', awayTeam: 'Bears', status: 'InProgress', rotationNumber: null })
const FINAL = makeGame({ id: 9, homeTeam: 'Rams', awayTeam: 'Lions', status: 'Final' })

function signInAs(roles: string[], userType = 'Employee', permissions: string[] = []): void {
  useAuthStore.getState().login('t', 'r', null, 'staff', roles, userType, permissions)
}

function renderPage(): ReturnType<typeof renderAt> {
  return renderAt(<GamesManagerPage />)
}

const rowOf = async (matchup: string): Promise<HTMLElement> =>
  (await screen.findByRole('button', { name: matchup })).closest('tr')!

beforeEach(() => {
  vi.resetAllMocks()
  signInAs(['LinesManager'])
  api.getAllSportTypes.mockResolvedValue(SPORTS)
  api.getGames.mockResolvedValue(paged<Game>([UPCOMING, LIVE, FINAL]))
  api.createGame.mockResolvedValue(UPCOMING)
  api.updateGame.mockResolvedValue(UPCOMING)
  api.updateGameStatus.mockResolvedValue(UPCOMING)
  api.deleteGame.mockResolvedValue()
})

afterEach(() => vi.restoreAllMocks())

describe('GamesManagerPage', () => {
  it('lists games with their status, periods and rotation', async () => {
    renderPage()

    const live = await rowOf('Bears @ Jets')
    expect(within(live).getByText('In Progress')).toBeInTheDocument()
    expect(within(live).getByText('—')).toBeInTheDocument()
    expect(within(await rowOf('Chiefs @ Bills')).getByText('501')).toBeInTheDocument()
    expect(api.getGames).toHaveBeenCalledWith({ sportTypeId: undefined, page: 1, pageSize: 25 })
  })

  it('offers the actions each status allows to a lines manager', async () => {
    renderPage()

    const names = async (matchup: string) =>
      within(await rowOf(matchup)).getAllByRole('button').map((b) => b.textContent).slice(1)
    expect(await names('Chiefs @ Bills')).toEqual(['Start', 'Lines', 'Edit', 'Delete'])
    expect(await names('Bears @ Jets')).toEqual(['Final', 'Lines'])
    expect(await names('Lions @ Rams')).toEqual([])
  })

  it('lets a lines maker (Lines.Write) open lines but not set games up', async () => {
    signInAs(['LinesMaker'], 'Employee', ['Lines.Write'])
    renderPage()

    const upcoming = await rowOf('Chiefs @ Bills')
    expect(within(upcoming).getAllByRole('button').map((b) => b.textContent)).toEqual(['Chiefs @ Bills', 'Lines'])
    expect(screen.queryByRole('button', { name: '+ New Game' })).not.toBeInTheDocument()
  })

  it('navigates to the game from the matchup and from Lines', async () => {
    renderPage()

    await userEvent.click(await screen.findByRole('button', { name: 'Chiefs @ Bills' }))
    expect(screen.getByTestId('location')).toHaveTextContent('/admin/games/7')
  })

  it('opens the lines of a game in progress', async () => {
    renderPage()

    await userEvent.click(within(await rowOf('Bears @ Jets')).getByRole('button', { name: 'Lines' }))
    expect(screen.getByTestId('location')).toHaveTextContent('/admin/games/8')
  })

  it('starts an upcoming game and finishes a game in progress', async () => {
    renderPage()

    await userEvent.click(within(await rowOf('Chiefs @ Bills')).getByRole('button', { name: 'Start' }))
    await userEvent.click(within(await rowOf('Bears @ Jets')).getByRole('button', { name: 'Final' }))

    await waitFor(() => expect(api.updateGameStatus).toHaveBeenCalledTimes(2))
    expect(api.updateGameStatus.mock.calls.map((c) => [c[0], c[1]])).toEqual([[7, { status: 'InProgress' }], [8, { status: 'Final' }]])
  })

  it('shows why a status change was refused', async () => {
    api.updateGameStatus.mockRejectedValue(httpError(409, { title: 'Game cannot move from Upcoming to InProgress.' }))
    renderPage()

    await userEvent.click(within(await rowOf('Chiefs @ Bills')).getByRole('button', { name: 'Start' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('Game cannot move from Upcoming to InProgress.')
  })

  it('deletes a game only once confirmed', async () => {
    const confirm = vi.spyOn(window, 'confirm').mockReturnValueOnce(false).mockReturnValueOnce(true)
    renderPage()
    const row = await rowOf('Chiefs @ Bills')

    await userEvent.click(within(row).getByRole('button', { name: 'Delete' }))
    expect(api.deleteGame).not.toHaveBeenCalled()

    await userEvent.click(within(row).getByRole('button', { name: 'Delete' }))
    await waitFor(() => expect(api.deleteGame).toHaveBeenCalledWith(7))
    expect(confirm).toHaveBeenLastCalledWith('Delete Chiefs @ Bills?')
  })

  it('shows why a delete was refused', async () => {
    vi.spyOn(window, 'confirm').mockReturnValue(true)
    api.deleteGame.mockRejectedValue(httpError(409, { error: 'The game has wagers.' }))
    renderPage()

    await userEvent.click(within(await rowOf('Chiefs @ Bills')).getByRole('button', { name: 'Delete' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('The game has wagers.')
  })

  it('filters by sport on the server and goes back to page 1', async () => {
    api.getGames.mockResolvedValue(paged([UPCOMING], { totalPages: 3, totalCount: 60, hasNextPage: true }))
    renderPage()
    await userEvent.click(await screen.findByRole('button', { name: 'Next' }))
    await waitFor(() => expect(api.getGames).toHaveBeenLastCalledWith({ sportTypeId: undefined, page: 2, pageSize: 25 }))

    await userEvent.selectOptions(screen.getByLabelText('Sport'), 'Football')
    await waitFor(() => expect(api.getGames).toHaveBeenLastCalledWith({ sportTypeId: 1, page: 1, pageSize: 25 }))

    await userEvent.selectOptions(screen.getByLabelText('Sport'), 'All sports')
    await waitFor(() => expect(api.getGames).toHaveBeenLastCalledWith({ sportTypeId: undefined, page: 1, pageSize: 25 }))
  })

  it('asks the server for one status, so the filter searches every page', async () => {
    api.getGames.mockImplementation(async ({ status }) =>
      status === 'Final' ? paged([FINAL]) : status ? paged([]) : paged([UPCOMING, LIVE], { totalPages: 2, hasNextPage: true }))
    renderPage()
    await rowOf('Chiefs @ Bills')
    // On page 2 of the open games, picking a status starts again at page 1.
    await userEvent.click(screen.getByRole('button', { name: 'Next' }))
    await waitFor(() => expect(api.getGames.mock.lastCall?.[0].page).toBe(2))

    await userEvent.selectOptions(screen.getByLabelText('Status'), 'Final')

    expect(await screen.findByRole('button', { name: 'Lions @ Rams' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Chiefs @ Bills' })).not.toBeInTheDocument()
    expect(api.getGames).toHaveBeenLastCalledWith({ sportTypeId: undefined, status: 'Final', page: 1, pageSize: 25 })

    await userEvent.selectOptions(screen.getByLabelText('Status'), 'Postponed')
    expect(await screen.findByText('No games found.')).toBeInTheDocument()
    expect(api.getGames).toHaveBeenLastCalledWith({ sportTypeId: undefined, status: 'Postponed', page: 1, pageSize: 25 })

    // "Open games" sends no status: the server's default list.
    await userEvent.selectOptions(screen.getByLabelText('Status'), 'Open games')
    expect(await screen.findByRole('button', { name: 'Chiefs @ Bills' })).toBeInTheDocument()
    expect(api.getGames.mock.lastCall?.[0].status).toBeUndefined()
  })

  it('pages through the games', async () => {
    api.getGames.mockImplementation(async ({ page }) =>
      paged([UPCOMING], { page, totalPages: 2, totalCount: 30, hasPreviousPage: page === 2, hasNextPage: page === 1 }))
    renderPage()

    expect(await screen.findByText('Page 1 of 2 (30 games)')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Previous' })).toBeDisabled()

    await userEvent.click(screen.getByRole('button', { name: 'Next' }))
    expect(await screen.findByText('Page 2 of 2 (30 games)')).toBeInTheDocument()
    await waitFor(() => expect(screen.getByRole('button', { name: 'Next' })).toBeDisabled())

    await userEvent.click(screen.getByRole('button', { name: 'Previous' }))
    expect(await screen.findByText('Page 1 of 2 (30 games)')).toBeInTheDocument()
  })

  it('hides paging when everything fits on one page', async () => {
    renderPage()
    await rowOf('Chiefs @ Bills')
    expect(screen.queryByRole('button', { name: 'Next' })).not.toBeInTheDocument()
  })

  it('says the games could not be loaded', async () => {
    api.getGames.mockRejectedValue(httpError(500))
    renderPage()

    expect(await screen.findByText('Could not load the games.')).toBeInTheDocument()
  })

  it('shows loading and the empty list', async () => {
    api.getGames.mockResolvedValue(paged<Game>([]))
    api.getAllSportTypes.mockRejectedValue(httpError(500))
    renderPage()

    expect(screen.getByText('Loading…')).toBeInTheDocument()
    expect(await screen.findByText('No games found.')).toBeInTheDocument()
    expect(within(screen.getByLabelText('Sport')).getAllByRole('option')).toHaveLength(1)
  })

  describe('new game', () => {
    async function openNewGame(): Promise<void> {
      renderPage()
      await userEvent.click(await screen.findByRole('button', { name: '+ New Game' }))
      expect(screen.getByRole('heading', { name: 'New Game' })).toBeInTheDocument()
    }

    it('creates a game with its periods, offering only active sports', async () => {
      await openNewGame()
      const sport = screen.getByLabelText('Sport', { selector: '#gameSport' })
      expect(within(sport).getAllByRole('option').map((o) => o.textContent)).toEqual(['Select sport…', 'Football'])

      await userEvent.selectOptions(sport, 'Football')
      await userEvent.type(screen.getByLabelText('Home Team'), 'Bills')
      await userEvent.type(screen.getByLabelText('Away Team'), 'Chiefs')
      fireEvent.change(screen.getByLabelText('Game Date / Time'), { target: { value: '2026-12-08T13:00' } })
      await userEvent.click(screen.getByRole('button', { name: '+ Add period' }))
      await userEvent.type(screen.getByLabelText('Period 2 description'), '1st Half')
      await userEvent.click(screen.getByRole('button', { name: 'Create Game' }))

      await waitFor(() => expect(api.createGame).toHaveBeenCalled())
      expect(api.createGame.mock.calls[0][0]).toEqual({
        sportTypeId: 1, homeTeam: 'Bills', awayTeam: 'Chiefs',
        gameDate: new Date('2026-12-08T13:00').toISOString(), rotationNumber: undefined,
        periods: [{ periodDescription: 'Full Game', periodNumber: 0 }, { periodDescription: '1st Half', periodNumber: 1 }],
      })
      await waitFor(() => expect(screen.queryByRole('heading', { name: 'New Game' })).not.toBeInTheDocument())
    })

    it('requires the sport, teams and date', async () => {
      await openNewGame()
      await userEvent.click(screen.getByRole('button', { name: 'Create Game' }))

      expect(await screen.findByText('Sport required')).toBeInTheDocument()
      expect(screen.getByText('Home team required')).toBeInTheDocument()
      expect(screen.getByText('Away team required')).toBeInTheDocument()
      expect(screen.getByText('Date required')).toBeInTheDocument()
      expect(api.createGame).not.toHaveBeenCalled()
    })

    it('says when a period has no description', async () => {
      await openNewGame()
      await userEvent.clear(screen.getByLabelText('Period 1 description'))
      await userEvent.click(screen.getByRole('button', { name: 'Create Game' }))

      expect(await screen.findByText('Every period needs a description.')).toBeInTheDocument()
    })

    it('removes a period but always keeps one', async () => {
      await openNewGame()
      expect(screen.queryByRole('button', { name: 'Remove period 1' })).not.toBeInTheDocument()

      await userEvent.click(screen.getByRole('button', { name: '+ Add period' }))
      await userEvent.click(screen.getByRole('button', { name: 'Remove period 1' }))

      expect(screen.getAllByLabelText(/^Period \d description$/)).toHaveLength(1)
      expect(screen.queryByRole('button', { name: /^Remove period/ })).not.toBeInTheDocument()
    })

    it('keeps the modal open with the reason when the create is refused', async () => {
      api.createGame.mockRejectedValue(httpError(400, { title: 'Game date must be in the future.' }))
      await openNewGame()
      await userEvent.selectOptions(screen.getByLabelText('Sport', { selector: '#gameSport' }), 'Football')
      await userEvent.type(screen.getByLabelText('Home Team'), 'Bills')
      await userEvent.type(screen.getByLabelText('Away Team'), 'Chiefs')
      fireEvent.change(screen.getByLabelText('Game Date / Time'), { target: { value: '2020-01-01T13:00' } })
      await userEvent.type(screen.getByLabelText('Rotation #'), '777')
      await userEvent.click(screen.getByRole('button', { name: 'Create Game' }))

      expect(await screen.findByRole('alert')).toHaveTextContent('Game date must be in the future.')
      expect(screen.getByRole('heading', { name: 'New Game' })).toBeInTheDocument()
      expect(api.createGame.mock.calls[0][0]).toMatchObject({ rotationNumber: '777' })
    })

    it('closes with Cancel', async () => {
      await openNewGame()
      await userEvent.click(screen.getByRole('button', { name: 'Cancel' }))
      expect(screen.queryByRole('heading', { name: 'New Game' })).not.toBeInTheDocument()
    })
  })

  describe('edit game', () => {
    it('edits the teams, date and rotation of an upcoming game', async () => {
      renderPage()
      await userEvent.click(within(await rowOf('Chiefs @ Bills')).getByRole('button', { name: 'Edit' }))

      expect(screen.getByRole('heading', { name: 'Edit Game' })).toBeInTheDocument()
      expect(screen.queryByLabelText('Sport', { selector: '#gameSport' })).not.toBeInTheDocument()
      expect(screen.queryByRole('button', { name: '+ Add period' })).not.toBeInTheDocument()
      expect(screen.getByLabelText('Home Team')).toHaveValue('Bills')
      // The UTC start, shown in the user's own time (whatever zone the tests run in).
      const start = new Date('2026-12-08T18:00:00Z')
      expect(screen.getByLabelText('Game Date / Time')).toHaveValue(format(start, "yyyy-MM-dd'T'HH:mm"))

      await userEvent.clear(screen.getByLabelText('Rotation #'))
      await userEvent.click(screen.getByRole('button', { name: 'Save Changes' }))

      await waitFor(() => expect(api.updateGame).toHaveBeenCalled())
      expect(api.updateGame.mock.calls[0]).toEqual([7, {
        homeTeam: 'Bills', awayTeam: 'Chiefs', gameDate: start.toISOString(), rotationNumber: undefined,
      }])
      await waitFor(() => expect(screen.queryByRole('heading', { name: 'Edit Game' })).not.toBeInTheDocument())
    })

    it('shows a refused edit in the modal and clears it on the next open', async () => {
      api.updateGame.mockRejectedValue(httpError(403))
      renderPage()
      const row = await rowOf('Chiefs @ Bills')
      await userEvent.click(within(row).getByRole('button', { name: 'Edit' }))
      await userEvent.click(screen.getByRole('button', { name: 'Save Changes' }))

      expect(await screen.findByRole('alert')).toHaveTextContent('You are not allowed to make this change.')

      await userEvent.click(screen.getByRole('button', { name: '×' }))
      await userEvent.click(within(row).getByRole('button', { name: 'Edit' }))
      expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    })
  })
})
