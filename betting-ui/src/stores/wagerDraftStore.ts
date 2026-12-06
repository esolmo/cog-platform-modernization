'use strict'

import { create } from 'zustand'
import type { WagerItemType, WagerSide, WagerType } from '@/types/betting'

export interface WagerDraftItem {
  gamePeriodId: number
  homeTeam: string
  awayTeam: string
  periodDescription: string
  itemType: WagerItemType
  side: WagerSide
  line: number
}

interface WagerDraftState {
  customerId: number | null
  wagerType: WagerType
  riskAmount: string
  /** Teasers only: the teaser picked. */
  teaserId: number | null
  /** If-bets only: a pushed leg still plays the next one. */
  continueOnPush: boolean
  items: WagerDraftItem[]
  setCustomer: (customerId: number) => void
  setWagerType: (wagerType: WagerType) => void
  setTeaserId: (teaserId: number | null) => void
  setContinueOnPush: (continueOnPush: boolean) => void
  setRiskAmount: (amount: string) => void
  addItem: (item: WagerDraftItem) => void
  removeItem: (gamePeriodId: number) => void
  clearDraft: () => void
}

export const useWagerDraftStore = create<WagerDraftState>()((set) => ({
  customerId: null,
  wagerType: 'Straight',
  riskAmount: '',
  teaserId: null,
  continueOnPush: false,
  items: [],

  setCustomer: (customerId) => set({ customerId }),
  setWagerType: (wagerType) => set({ wagerType }),
  setTeaserId: (teaserId) => set({ teaserId }),
  setContinueOnPush: (continueOnPush) => set({ continueOnPush }),
  setRiskAmount: (riskAmount) => set({ riskAmount }),

  addItem: (item) =>
    set((state) => ({
      items: [...state.items.filter((i) => i.gamePeriodId !== item.gamePeriodId), item],
    })),

  removeItem: (gamePeriodId) =>
    set((state) => ({
      items: state.items.filter((i) => i.gamePeriodId !== gamePeriodId),
    })),

  clearDraft: () =>
    set({ customerId: null, wagerType: 'Straight', riskAmount: '', teaserId: null, continueOnPush: false, items: [] }),
}))
