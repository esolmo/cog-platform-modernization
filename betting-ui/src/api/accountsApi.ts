'use strict'

import { accountsClient } from './client'
import type { PlayerAccount } from '@/types/account'

export const accountsApi = {
  /** A customer's account: its own login may read it (accounts-service refuses anyone else's). */
  getAccount: async (customerId: number): Promise<PlayerAccount> => {
    const { data } = await accountsClient.get<PlayerAccount>(`/customers/${customerId}`)
    return data
  },
}
