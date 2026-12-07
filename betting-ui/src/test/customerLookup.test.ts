import { describe, it, expect, vi, beforeEach } from 'vitest'
import { AxiosError, AxiosHeaders } from 'axios'
import { apiClient } from '@/api/client'
import { bettingApi } from '@/api/bettingApi'
import { customerLookupError, isCustomerId } from '@/lib/customerLookup'

vi.mock('@/api/client', () => ({ apiClient: { get: vi.fn() } }))

function httpError(status: number, title?: string): AxiosError {
  const headers = new AxiosHeaders()
  return new AxiosError('failed', String(status), { headers }, null, {
    status, statusText: '', headers, config: { headers }, data: title ? { title } : {},
  })
}

const CUST = { id: 31, loginName: 'cust31', agentId: 77, status: 'Active', canWager: true }

describe('customer lookup', () => {
  beforeEach(() => vi.mocked(apiClient.get).mockReset())

  it('treats positive whole numbers as ids, anything else as a login', () => {
    expect(isCustomerId('31')).toBe(true)
    expect(isCustomerId('0')).toBe(false)
    expect(isCustomerId('-3')).toBe(false)
    expect(isCustomerId('3.5')).toBe(false)
    expect(isCustomerId('cust31')).toBe(false)
    expect(isCustomerId('1234567890')).toBe(false)
  })

  it('looks a login up by login', async () => {
    vi.mocked(apiClient.get).mockResolvedValue({ data: CUST })

    await expect(bettingApi.findCustomer(' cust31 ')).resolves.toEqual(CUST)
    expect(apiClient.get).toHaveBeenCalledExactlyOnceWith('/customers/lookup', { params: { login: 'cust31' } })
  })

  it('looks digits up as an id, then as a login when no customer has that id', async () => {
    vi.mocked(apiClient.get).mockRejectedValueOnce(httpError(404)).mockResolvedValueOnce({ data: CUST })

    await expect(bettingApi.findCustomer('31')).resolves.toEqual(CUST)
    expect(apiClient.get).toHaveBeenNthCalledWith(1, '/customers/31')
    expect(apiClient.get).toHaveBeenNthCalledWith(2, '/customers/lookup', { params: { login: '31' } })
  })

  it('does not fall back to the login when the id lookup fails otherwise', async () => {
    vi.mocked(apiClient.get).mockRejectedValueOnce(httpError(503))

    await expect(bettingApi.findCustomer('31')).rejects.toThrow()
    expect(apiClient.get).toHaveBeenCalledOnce()
  })

  it('explains each failure', () => {
    expect(customerLookupError(httpError(404))).toBe('No customer with that login or ID.')
    expect(customerLookupError(httpError(503))).toBe('Customers cannot be looked up right now; please retry.')
    expect(customerLookupError(httpError(400, 'Enter a customer login.'))).toBe('Enter a customer login.')
    expect(customerLookupError(new Error('boom'))).toBe('The customer could not be looked up; please retry.')
  })
})
