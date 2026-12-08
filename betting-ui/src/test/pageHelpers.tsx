/* eslint-disable react-refresh/only-export-components -- test helpers, never hot-reloaded */
import type { ReactElement } from 'react'
import { render, type RenderResult } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom'
import { AxiosError, AxiosHeaders } from 'axios'
import type { Game, LineSet, PagedResult } from '@/types/betting'

/** An axios failure with the given status and body, as the API layer would throw it. */
export function httpError(status: number, data: unknown = {}): AxiosError {
  const headers = new AxiosHeaders()
  return new AxiosError('failed', String(status), { headers }, null, {
    status, statusText: '', headers, config: { headers }, data,
  })
}

export function paged<T>(items: T[], extra: Partial<PagedResult<T>> = {}): PagedResult<T> {
  return {
    items, totalCount: items.length, page: 1, pageSize: 25, totalPages: 1,
    hasPreviousPage: false, hasNextPage: false, ...extra,
  }
}

export const LINES: LineSet = {
  id: 1, spread: -3, spreadJuice: -110, homeMoneyLine: -150, awayMoneyLine: 130, total: 47.5,
  overJuice: -105, underJuice: -115, offeringSpread: true, offeringMoneyLine: true, offeringTotal: true, lastModified: '',
}

export function makeGame(overrides: Partial<Game> = {}): Game {
  return {
    id: 7, sportTypeId: 1, sportName: 'Football', homeTeam: 'Bills', awayTeam: 'Chiefs',
    gameDate: '2026-12-08T18:00:00Z', status: 'Upcoming', rotationNumber: '501',
    periods: [{ id: 70, periodDescription: 'Game', periodNumber: 0, lines: LINES }],
    ...overrides,
  }
}

/** Shows where the router is, so a test can assert on navigation. */
export function LocationProbe(): ReactElement {
  const location = useLocation()
  return <div data-testid="location">{location.pathname}</div>
}

/** Renders a page at a route, with a fresh query client and a probe of the current path. */
export function renderAt(element: ReactElement, { path = '/', at = '/' }: { path?: string; at?: string } = {}): RenderResult & { client: QueryClient } {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false }, mutations: { retry: false } } })
  const result = render(
    <QueryClientProvider client={client}>
      <MemoryRouter initialEntries={[at]}>
        <Routes>
          <Route path={path} element={element} />
          <Route path="*" element={null} />
        </Routes>
        <LocationProbe />
      </MemoryRouter>
    </QueryClientProvider>,
  )
  return { ...result, client }
}
