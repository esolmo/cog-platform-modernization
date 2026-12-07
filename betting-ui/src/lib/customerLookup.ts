import { isAxiosError } from 'axios'

/** A login made only of digits is looked up as an id first, then as a login. */
export function isCustomerId(text: string): boolean {
  return /^[1-9]\d{0,8}$/.test(text)
}

/** Whether a request failed with 404. */
export function isNotFound(error: unknown): boolean {
  return isAxiosError(error) && error.response?.status === 404
}

/** Whether a lookup failed because no visible customer has that login or id. */
export const isCustomerNotFound = isNotFound

/** What to tell the ticket writer when a customer cannot be opened. */
export function customerLookupError(error: unknown): string {
  if (isAxiosError<{ title?: string }>(error)) {
    const status = error.response?.status
    if (status === 404) return 'No customer with that login or ID.'
    if (status === 503) return 'Customers cannot be looked up right now; please retry.'
    if (status === 400 && error.response?.data?.title) return error.response.data.title
  }
  return 'The customer could not be looked up; please retry.'
}
