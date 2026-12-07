// @vitest-environment jsdom
import { describe, it, expect, vi, beforeEach } from 'vitest'
import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { SportsManagerPage } from '@/pages/admin/SportsManagerPage'
import { bettingApi } from '@/api/bettingApi'
import type { SportTypeDetail } from '@/types/betting'
import { httpError, renderAt } from './pageHelpers'

vi.mock('@/api/bettingApi', () => ({
  bettingApi: { getAllSportTypes: vi.fn(), createSportType: vi.fn(), updateSportType: vi.fn() },
}))
const api = vi.mocked(bettingApi)

const NFL: SportTypeDetail = { id: 1, name: 'Football', code: 'NFL', isActive: true, displayOrder: 2 }
const NBA: SportTypeDetail = { id: 2, name: 'Basketball', code: 'NBA', isActive: false, displayOrder: 1 }

beforeEach(() => {
  vi.resetAllMocks()
  api.getAllSportTypes.mockResolvedValue([NFL, NBA])
  api.createSportType.mockResolvedValue({ ...NFL, id: 3 })
  api.updateSportType.mockResolvedValue(NFL)
})

const dialogSubmit = (name: string | RegExp) => screen.getByRole('button', { name })

describe('SportsManagerPage', () => {
  it('lists sport types by display order without reordering the cached list', async () => {
    const cached = [NFL, NBA]
    api.getAllSportTypes.mockResolvedValue(cached)
    renderAt(<SportsManagerPage />)

    const rows = await screen.findAllByRole('row')
    expect(rows.slice(1).map((r) => within(r).getAllByRole('cell')[0].textContent)).toEqual(['NBA', 'NFL'])
    expect(within(rows[1]).getByText('Inactive')).toBeInTheDocument()
    expect(within(rows[2]).getByText('Active')).toBeInTheDocument()
    expect(cached).toEqual([NFL, NBA])
  })

  it('shows loading, then the empty state', async () => {
    api.getAllSportTypes.mockResolvedValue([])
    renderAt(<SportsManagerPage />)

    expect(screen.getByText('Loading…')).toBeInTheDocument()
    expect(await screen.findByText('No sport types configured.')).toBeInTheDocument()
  })

  it('says the list could not be loaded instead of claiming it is empty', async () => {
    api.getAllSportTypes.mockRejectedValue(httpError(500))
    renderAt(<SportsManagerPage />)

    expect(await screen.findByText('Could not load the sport types.')).toBeInTheDocument()
    expect(screen.queryByText('No sport types configured.')).not.toBeInTheDocument()
  })

  it('creates a sport type with an upper-cased code and closes the modal', async () => {
    renderAt(<SportsManagerPage />)
    await userEvent.click(await screen.findByRole('button', { name: '+ New Sport Type' }))
    expect(screen.getByRole('heading', { name: 'New Sport Type' })).toBeInTheDocument()

    await userEvent.type(screen.getByLabelText('Name'), 'Hockey')
    await userEvent.type(screen.getByLabelText('Code'), 'nhl')
    await userEvent.clear(screen.getByLabelText('Display Order'))
    await userEvent.type(screen.getByLabelText('Display Order'), '3')
    await userEvent.click(screen.getByLabelText('Active'))
    await userEvent.click(dialogSubmit('Create'))

    await waitFor(() => expect(api.createSportType).toHaveBeenCalled())
    expect(api.createSportType.mock.calls[0][0]).toEqual({ name: 'Hockey', code: 'NHL', isActive: false, displayOrder: 3 })
    await waitFor(() => expect(screen.queryByRole('heading', { name: 'New Sport Type' })).not.toBeInTheDocument())
    expect(api.getAllSportTypes).toHaveBeenCalledTimes(2)
  })

  it('validates the form before sending anything', async () => {
    renderAt(<SportsManagerPage />)
    await userEvent.click(await screen.findByRole('button', { name: '+ New Sport Type' }))
    await userEvent.type(screen.getByLabelText('Code'), 'TOOLONGCODE')
    await userEvent.click(dialogSubmit('Create'))

    expect(await screen.findByText('Name required')).toBeInTheDocument()
    expect(screen.getByText('Max 10 chars')).toBeInTheDocument()
    expect(api.createSportType).not.toHaveBeenCalled()
  })

  it('requires a code', async () => {
    renderAt(<SportsManagerPage />)
    await userEvent.click(await screen.findByRole('button', { name: '+ New Sport Type' }))
    await userEvent.type(screen.getByLabelText('Name'), 'Golf')
    await userEvent.click(dialogSubmit('Create'))

    expect(await screen.findByText('Code required')).toBeInTheDocument()
  })

  it('edits a sport type with its current values filled in', async () => {
    renderAt(<SportsManagerPage />)
    const nflRow = (await screen.findByText('NFL')).closest('tr')!
    await userEvent.click(within(nflRow).getByRole('button', { name: 'Edit' }))

    expect(screen.getByRole('heading', { name: 'Edit Sport Type' })).toBeInTheDocument()
    expect(screen.getByLabelText('Name')).toHaveValue('Football')
    expect(screen.getByLabelText('Active')).toBeChecked()

    await userEvent.clear(screen.getByLabelText('Name'))
    await userEvent.type(screen.getByLabelText('Name'), 'American Football')
    await userEvent.click(dialogSubmit('Save Changes'))

    await waitFor(() => expect(api.updateSportType).toHaveBeenCalledWith(1, expect.objectContaining({ name: 'American Football', code: 'NFL' })))
    await waitFor(() => expect(screen.queryByRole('heading', { name: 'Edit Sport Type' })).not.toBeInTheDocument())
  })

  it('keeps the modal open and shows why a create was refused', async () => {
    api.createSportType.mockRejectedValue(httpError(409, { title: 'A sport type with that code exists.' }))
    renderAt(<SportsManagerPage />)
    await userEvent.click(await screen.findByRole('button', { name: '+ New Sport Type' }))
    await userEvent.type(screen.getByLabelText('Name'), 'Football')
    await userEvent.type(screen.getByLabelText('Code'), 'NFL')
    await userEvent.click(dialogSubmit('Create'))

    expect(await screen.findByRole('alert')).toHaveTextContent('A sport type with that code exists.')
    expect(screen.getByRole('heading', { name: 'New Sport Type' })).toBeInTheDocument()
  })

  it('shows a refused update in the modal, and clears it when the modal is opened again', async () => {
    api.updateSportType.mockRejectedValue(httpError(403))
    renderAt(<SportsManagerPage />)
    const nbaRow = (await screen.findByText('NBA')).closest('tr')!
    await userEvent.click(within(nbaRow).getByRole('button', { name: 'Edit' }))
    await userEvent.click(dialogSubmit('Save Changes'))

    expect(await screen.findByRole('alert')).toHaveTextContent('You are not allowed to make this change.')

    await userEvent.click(screen.getByRole('button', { name: 'Cancel' }))
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    await userEvent.click(within(nbaRow).getByRole('button', { name: 'Edit' }))
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })

  it('closes the modal from the × button without saving', async () => {
    renderAt(<SportsManagerPage />)
    await userEvent.click(await screen.findByRole('button', { name: '+ New Sport Type' }))
    await userEvent.click(screen.getByRole('button', { name: '×' }))

    expect(screen.queryByRole('heading', { name: 'New Sport Type' })).not.toBeInTheDocument()
    expect(api.createSportType).not.toHaveBeenCalled()
  })

  it('falls back to a generic message when the failure has no reason', async () => {
    api.createSportType.mockRejectedValue(new Error('offline'))
    renderAt(<SportsManagerPage />)
    await userEvent.click(await screen.findByRole('button', { name: '+ New Sport Type' }))
    await userEvent.type(screen.getByLabelText('Name'), 'Golf')
    await userEvent.type(screen.getByLabelText('Code'), 'PGA')
    await userEvent.click(dialogSubmit('Create'))

    expect(await screen.findByRole('alert')).toHaveTextContent('The change was not saved.')
  })
})
