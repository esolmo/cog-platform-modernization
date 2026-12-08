'use strict'

import { apiClient } from './client'
import { isNotFound } from '@/lib/apiError'
import { isCustomerId, isCustomerNotFound } from '@/lib/customerLookup'
import type {
  CustomerWagerQuery,
  CreateGamePeriodRequest,
  CreateGameRequest,
  CreateSportTypeRequest,
  CreateWagerRequest,
  CustomerSummary,
  CustomerTeasers,
  LineShade,
  LineSet,
  Game,
  GameStatus,
  GamePeriod,
  GradeGameRequest,
  GradeGameResponse,
  PagedResult,
  SetMoneyLineRequest,
  SetSpreadRequest,
  SetTotalRequest,
  SportType,
  SportTypeDetail,
  Teaser,
  UpdateGameRequest,
  UpdateGameStatusRequest,
  UpdateSportTypeRequest,
  Wager,
  WagerQuote,
} from '@/types/betting'

export const bettingApi = {
  getSportTypes: async (): Promise<SportType[]> => {
    const { data } = await apiClient.get<SportType[]>('/games/sports')
    return data
  },

  getGames: async (params: {
    sportTypeId?: number
    dateFrom?: string
    dateTo?: string
    /** One status (any, finished ones included); without it the open games are listed. */
    status?: GameStatus
    page?: number
    pageSize?: number
  }): Promise<PagedResult<Game>> => {
    const { data } = await apiClient.get<PagedResult<Game>>('/games', { params })
    return data
  },

  getGame: async (id: number): Promise<Game> => {
    const { data } = await apiClient.get<Game>(`/games/${id}`)
    return data
  },

  /** Every teaser not suspended, whoever it is offered to. */
  getTeasers: async (): Promise<Teaser[]> => {
    const { data } = await apiClient.get<Teaser[]>('/teasers')
    return data
  },

  /**
   * Opens a customer to take a wager for, by login or by id (legacy BetMaker). Digits are tried as an
   * id first, then as a login. Only customers the caller may wager for are found (404 otherwise).
   */
  findCustomer: async (loginOrId: string): Promise<CustomerSummary> => {
    const text = loginOrId.trim()
    if (isCustomerId(text)) {
      try {
        const { data } = await apiClient.get<CustomerSummary>(`/customers/${text}`)
        return data
      } catch (error) {
        if (!isCustomerNotFound(error)) throw error
      }
    }
    const { data } = await apiClient.get<CustomerSummary>('/customers/lookup', { params: { login: text } })
    return data
  },

  /** The teasers this customer can place: its own list, or the base offering. */
  getCustomerTeasers: async (customerId: number): Promise<CustomerTeasers> => {
    const { data } = await apiClient.get<CustomerTeasers>(`/customers/${customerId}/teasers`)
    return data
  },

  /** The prices and to-win placing this wager now would accept; places nothing. */
  quoteWager: async (request: CreateWagerRequest): Promise<WagerQuote> => {
    const { data } = await apiClient.post<WagerQuote>('/wagers/quote', request)
    return data
  },

  createWager: async (request: CreateWagerRequest): Promise<Wager> => {
    const { data } = await apiClient.post<Wager>('/wagers', request)
    return data
  },

  getWager: async (id: number): Promise<Wager> => {
    const { data } = await apiClient.get<Wager>(`/wagers/${id}`)
    return data
  },

  /**
   * A customer's wagers, newest first: the open (pending) or settled ones, in a period when
   * given (settled wagers by when they were graded, the rest by when placed; `to` exclusive).
   */
  getWagersByCustomer: async (customerId: number, query: CustomerWagerQuery = {}): Promise<PagedResult<Wager>> => {
    const { status, from, to, page = 1, pageSize = 25 } = query
    const { data } = await apiClient.get<PagedResult<Wager>>('/wagers', {
      params: {
        customerId,
        ...(status ? { status } : {}),
        ...(from ? { from: from.toISOString() } : {}),
        ...(to ? { to: to.toISOString() } : {}),
        page,
        pageSize,
      },
    })
    return data
  },

  getPendingWagers: async (agentId: number, page = 1, pageSize = 50): Promise<PagedResult<Wager>> => {
    const { data } = await apiClient.get<PagedResult<Wager>>('/wagers/pending', {
      params: { agentId, page, pageSize },
    })
    return data
  },

  cancelWager: async (id: number): Promise<void> => {
    await apiClient.delete(`/wagers/${id}`)
  },

  // ── Admin: sport types ────────────────────────────────────────────────────

  getAllSportTypes: async (): Promise<SportTypeDetail[]> => {
    const { data } = await apiClient.get<SportTypeDetail[]>('/games/sports', {
      params: { includeInactive: true },
    })
    return data
  },

  createSportType: async (request: CreateSportTypeRequest): Promise<SportTypeDetail> => {
    const { data } = await apiClient.post<SportTypeDetail>('/games/sports', request)
    return data
  },

  updateSportType: async (id: number, request: UpdateSportTypeRequest): Promise<SportTypeDetail> => {
    const { data } = await apiClient.put<SportTypeDetail>(`/games/sports/${id}`, request)
    return data
  },

  // ── Admin: games ──────────────────────────────────────────────────────────

  createGame: async (request: CreateGameRequest): Promise<Game> => {
    const { data } = await apiClient.post<Game>('/games', request)
    return data
  },

  updateGame: async (id: number, request: UpdateGameRequest): Promise<Game> => {
    const { data } = await apiClient.put<Game>(`/games/${id}`, request)
    return data
  },

  updateGameStatus: async (id: number, request: UpdateGameStatusRequest): Promise<Game> => {
    const { data } = await apiClient.patch<Game>(`/games/${id}/status`, request)
    return data
  },

  deleteGame: async (id: number): Promise<void> => {
    await apiClient.delete(`/games/${id}`)
  },

  addPeriod: async (gameId: number, request: CreateGamePeriodRequest): Promise<GamePeriod> => {
    const { data } = await apiClient.post<GamePeriod>(`/games/${gameId}/periods`, request)
    return data
  },

  removePeriod: async (gameId: number, periodId: number): Promise<void> => {
    await apiClient.delete(`/games/${gameId}/periods/${periodId}`)
  },

  /** Grades the game from its period scores and settles its wagers (Admin, LinesManager). */
  gradeGame: async (gameId: number, request: GradeGameRequest): Promise<GradeGameResponse> => {
    const { data } = await apiClient.post<GradeGameResponse>(`/games/${gameId}/grade`, request)
    return data
  },

  // ── Admin: lines ──────────────────────────────────────────────────────────

  setSpread: async (periodId: number, request: SetSpreadRequest): Promise<void> => {
    await apiClient.put(`/lines/${periodId}/spread`, request)
  },

  setMoneyLine: async (periodId: number, request: SetMoneyLineRequest): Promise<void> => {
    await apiClient.put(`/lines/${periodId}/moneyline`, request)
  },

  setTotal: async (periodId: number, request: SetTotalRequest): Promise<void> => {
    await apiClient.put(`/lines/${periodId}/total`, request)
  },

  // ── Agent shades (lines managers, Admin; master agents and agents for their own tree) ──

  /** The lines this agent's customers are offered (its shade, or the nearest one above it). */
  getAgentLines: async (periodId: number, agentId: number): Promise<LineSet> => {
    const { data } = await apiClient.get<LineSet>(`/lines/${periodId}`, { params: { agentId } })
    return data
  },

  /** The agent's own shade on the period, or null when it has none of its own. */
  getShade: async (periodId: number, agentId: number): Promise<LineShade | null> => {
    try {
      const { data } = await apiClient.get<LineShade>(`/lines/${periodId}/shade/${agentId}`)
      return data
    } catch (error) {
      if (isNotFound(error)) return null
      throw error
    }
  },

  applyShade: async (periodId: number, shade: LineShade): Promise<void> => {
    await apiClient.post(`/lines/${periodId}/shade`, shade)
  },

  removeShade: async (periodId: number, agentId: number): Promise<void> => {
    await apiClient.delete(`/lines/${periodId}/shade/${agentId}`)
  },
}
