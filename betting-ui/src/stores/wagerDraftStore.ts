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
  /** The customer's login, as opened on the wager entry page (for display). */
  customerLoginName: string | null
  wagerType: WagerType
  riskAmount: string
  /** Teasers only: the teaser picked. */
  teaserId: number | null
  /** If-bets only: a pushed leg still plays the next one. */
  continueOnPush: boolean
  items: WagerDraftItem[]
  /**
   * Straights only: what each pick risks, by game period. Every pick is its own bet (legacy
   * "Your Current Wagers"), so each has its own amount.
   */
  stakes: Record<number, string>
  setCustomer: (customerId: number, loginName?: string | null) => void
  setWagerType: (wagerType: WagerType) => void
  setTeaserId: (teaserId: number | null) => void
  setContinueOnPush: (continueOnPush: boolean) => void
  setRiskAmount: (amount: string) => void
  setStake: (gamePeriodId: number, amount: string) => void
  addItem: (item: WagerDraftItem) => void
  removeItem: (gamePeriodId: number) => void
  /** Takes the picks off the slip, keeping the bet type chosen. */
  clearPicks: () => void
  clearDraft: () => void
}

export const useWagerDraftStore = create<WagerDraftState>()((set) => ({
  customerId: null,
  customerLoginName: null,
  wagerType: 'Straight',
  riskAmount: '',
  teaserId: null,
  continueOnPush: false,
  items: [],
  stakes: {},

  setCustomer: (customerId, loginName = null) => set({ customerId, customerLoginName: loginName }),
  setWagerType: (wagerType) => set({ wagerType }),
  setTeaserId: (teaserId) => set({ teaserId }),
  setContinueOnPush: (continueOnPush) => set({ continueOnPush }),
  setRiskAmount: (riskAmount) => set({ riskAmount }),
  setStake: (gamePeriodId, amount) => set((state) => ({ stakes: { ...state.stakes, [gamePeriodId]: amount } })),

  addItem: (item) =>
    set((state) => ({
      items: [...state.items.filter((i) => i.gamePeriodId !== item.gamePeriodId), item],
    })),

  removeItem: (gamePeriodId) =>
    set((state) => ({
      items: state.items.filter((i) => i.gamePeriodId !== gamePeriodId),
      stakes: Object.fromEntries(Object.entries(state.stakes).filter(([id]) => Number(id) !== gamePeriodId)),
    })),

  clearPicks: () => set({ items: [], stakes: {}, riskAmount: '' }),

  clearDraft: () =>
    set({ customerId: null, customerLoginName: null, wagerType: 'Straight', riskAmount: '', teaserId: null, continueOnPush: false, items: [], stakes: {} }),
}))
