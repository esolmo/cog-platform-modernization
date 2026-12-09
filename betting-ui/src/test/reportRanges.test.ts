import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest'
import { parseReportRange, reportRangeStart } from '@/lib/reportRanges'

/** Wednesday, December 9 2026, 3 PM local time. */
const NOW = new Date(2026, 11, 9, 15)

beforeEach(() => {
  vi.useFakeTimers({ toFake: ['Date'] })
  vi.setSystemTime(NOW)
})

afterEach(() => vi.useRealTimers())

describe('reportRangeStart', () => {
  it.each([
    ['today', new Date(2026, 11, 9)],
    ['week', new Date(2026, 11, 7)],
    ['4w', new Date(2026, 10, 16)],
    ['90d', new Date(2026, 8, 11)],
  ] as const)('starts %s at local midnight', (range, start) => {
    expect(reportRangeStart(range, NOW)).toEqual(start)
  })

  it('counts from the time it is given, not the clock', () => {
    const lastSunday = new Date(2026, 11, 6, 23)
    expect(reportRangeStart('week', lastSunday)).toEqual(new Date(2026, 10, 30))
    expect(reportRangeStart('4w', lastSunday)).toEqual(new Date(2026, 10, 9))
  })

  it('counts from now when no time is given', () => {
    expect(reportRangeStart('today')).toEqual(new Date(2026, 11, 9))
  })
})

describe('parseReportRange', () => {
  it('takes an allowed period and falls back on anything else', () => {
    expect(parseReportRange('4w', ['week', '4w'], 'week')).toBe('4w')
    expect(parseReportRange('90d', ['week', '4w'], 'week')).toBe('week')
    expect(parseReportRange('bogus', ['today'], 'all')).toBe('all')
    expect(parseReportRange(null, ['today'], 'all')).toBe('all')
  })
})
