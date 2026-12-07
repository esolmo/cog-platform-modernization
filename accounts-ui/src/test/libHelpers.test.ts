import { describe, it, expect } from 'vitest';
import { apiErrorMessage, isNotFound } from '../lib/apiError';
import { formatDay, localIsoDate, mondayOfWeekIso, nextSundayIso } from '../lib/dates';
import { httpError } from './helpers';

describe('apiErrorMessage', () => {
  it('prefers the ProblemDetails title', () => {
    expect(apiErrorMessage(httpError(409, { title: 'Login taken', error: 'x' }), 'fallback')).toBe('Login taken');
  });

  it('reads { error } from older endpoints', () => {
    expect(apiErrorMessage(httpError(400, { error: 'Batch cannot exceed 200 transactions.' }), 'fallback'))
      .toBe('Batch cannot exceed 200 transactions.');
  });

  it('explains a role refusal, which has no body', () => {
    expect(apiErrorMessage(httpError(403, null), 'fallback')).toBe('You are not allowed to make this change.');
  });

  it.each([
    ['a 500 without a reason', httpError(500)],
    ['a network failure', new Error('Network Error')],
    ['something that is not an error', 'boom'],
  ])('falls back for %s', (_case, error) => {
    expect(apiErrorMessage(error, 'The change was not saved.')).toBe('The change was not saved.');
  });
});

describe('isNotFound', () => {
  it('is true only for a 404 response', () => {
    expect(isNotFound(httpError(404))).toBe(true);
    expect(isNotFound(httpError(500))).toBe(false);
    expect(isNotFound(new Error('404'))).toBe(false);
  });
});

describe('dates', () => {
  // Local times: what the user's own calendar says, wherever the test runs.
  const local = (y: number, m: number, d: number, h = 12) => new Date(y, m - 1, d, h);

  it('formats a local date as yyyy-MM-dd, even late in the evening', () => {
    expect(localIsoDate(local(2026, 12, 5, 23))).toBe('2026-12-05');
  });

  it.each([
    [local(2026, 12, 6), '2026-12-06'], // Sunday: this week ends today
    [local(2026, 12, 7), '2026-12-13'], // Monday
    [local(2026, 12, 12, 23), '2026-12-13'], // Saturday night (UTC is already Sunday west of Greenwich)
    [local(2026, 12, 31), '2027-01-03'], // across the year
  ])('the week from %s ends on %s', (now, expected) => {
    expect(nextSundayIso(now)).toBe(expected);
  });

  it.each([
    [local(2026, 12, 7), '2026-12-07'], // Monday
    [local(2026, 12, 9), '2026-12-07'], // Wednesday
    [local(2026, 12, 13, 23), '2026-12-07'], // Sunday night belongs to the week that started Monday
    [local(2027, 1, 2), '2026-12-28'], // across the year
  ])('the week of %s starts on %s', (now, expected) => {
    expect(mondayOfWeekIso(now)).toBe(expected);
  });

  it('defaults to today', () => {
    expect(nextSundayIso()).toMatch(/^\d{4}-\d{2}-\d{2}$/);
    expect(mondayOfWeekIso()).toMatch(/^\d{4}-\d{2}-\d{2}$/);
  });

  it('shows a date-only value as that calendar day in any time zone', () => {
    expect(formatDay('2026-12-06')).toBe('Dec 6, 2026');
  });

  it('shows a timestamp on its local day', () => {
    expect(formatDay(local(2026, 12, 6, 9).toISOString())).toBe('Dec 6, 2026');
  });
});
