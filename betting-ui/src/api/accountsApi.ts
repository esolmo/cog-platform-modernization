'use strict'

import { accountsClient } from './client'
import type { AccountTransaction, PlayerAccount, TransactionQuery } from '@/types/account'
import type { PagedResult } from '@/types/betting'

export const accountsApi = {
  /** A customer's account: its own login may read it (accounts-service refuses anyone else's). */
  getAccount: async (customerId: number): Promise<PlayerAccount> => {
    const { data } = await accountsClient.get<PlayerAccount>(`/customers/${customerId}`)
    return data
  },

  /** A customer's transactions, newest first, in a period when given (`to` exclusive). */
  getTransactions: async (customerId: number, query: TransactionQuery = {}): Promise<PagedResult<AccountTransaction>> => {
    const { from, to, excludeWagers = false, page = 1, pageSize = 25 } = query
    const { data } = await accountsClient.get<PagedResult<AccountTransaction>>(`/transactions/by-customer/${customerId}`, {
      params: {
        ...(from ? { from: from.toISOString() } : {}),
        ...(to ? { to: to.toISOString() } : {}),
        ...(excludeWagers ? { excludeWagers: true } : {}),
        page,
        pageSize,
      },
    })
    return data
  },
}
