import { describe, it, expect } from 'vitest';
import { AxiosError, AxiosHeaders } from 'axios';
import { isStaleDrawingError, purchaseErrorMessage } from '../lib/purchaseError';

function apiError(status: number, data: unknown): AxiosError {
  return new AxiosError('Request failed', 'ERR_BAD_REQUEST', undefined, undefined, {
    status,
    statusText: '',
    data,
    headers: {},
    config: { headers: new AxiosHeaders() },
  });
}

describe('purchaseErrorMessage', () => {
  it("shows lottery-service's error", () => {
    const error = apiError(422, { error: 'Sales for this drawing closed 5 minutes before the draw.', code: 'SALES_CLOSED' });
    expect(purchaseErrorMessage(error)).toBe('Sales for this drawing closed 5 minutes before the draw.');
  });

  it('falls back to a ProblemDetails title', () => {
    expect(purchaseErrorMessage(apiError(403, { title: 'Only customer logins can buy lottery tickets.' })))
      .toBe('Only customer logins can buy lottery tickets.');
  });

  it('is generic for network and unknown errors', () => {
    expect(purchaseErrorMessage(new Error('Network Error'))).toBe('Purchase failed. Please try again.');
    expect(purchaseErrorMessage(apiError(500, 'oops'))).toBe('Purchase failed. Please try again.');
  });
});

describe('isStaleDrawingError', () => {
  it.each(['SALES_CLOSED', 'DRAWING_EXPIRED', 'DRAWING_NOT_FOUND'])('is true for %s', (code) => {
    expect(isStaleDrawingError(apiError(422, { error: 'x', code }))).toBe(true);
  });

  it('is false for other failures', () => {
    expect(isStaleDrawingError(apiError(422, { error: 'x', code: 'INSUFFICIENT_BALANCE' }))).toBe(false);
    expect(isStaleDrawingError(new Error('Network Error'))).toBe(false);
  });
});
