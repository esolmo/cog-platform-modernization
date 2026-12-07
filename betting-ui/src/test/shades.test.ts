import { describe, it, expect } from 'vitest'
import { AxiosError, AxiosHeaders } from 'axios'
import { describeLines, shadeErrorMessage, toShadeEntry, toShadeRequest, EMPTY_SHADE } from '@/lib/shades'
import type { LineSet } from '@/types/betting'

function httpError(status: number, title?: string): AxiosError {
  const headers = new AxiosHeaders()
  return new AxiosError('failed', String(status), { headers }, null, {
    status, statusText: '', headers, config: { headers }, data: title ? { title } : {},
  })
}

const LINES: LineSet = {
  id: 1, spread: -3.5, spreadJuice: -110, homeMoneyLine: -150, awayMoneyLine: 130, total: 47.5,
  overJuice: -110, underJuice: -110, offeringSpread: true, offeringMoneyLine: true, offeringTotal: true, lastModified: '',
}

describe('shades', () => {
  it('builds the request from the entry, blank fields being no adjustment', () => {
    expect(toShadeRequest(7, { spread: '-0.5', homeMoneyLine: ' 10 ', awayMoneyLine: '', total: '' })).toEqual({
      agentId: 7, spreadAdjustment: -0.5, homeMoneyLineAdjustment: 10, awayMoneyLineAdjustment: null, totalAdjustment: null,
    })
  })

  it.each([
    [{ ...EMPTY_SHADE, spread: '-0.25' }, 'The spread shade must be in half points, at most 10.'],
    [{ ...EMPTY_SHADE, total: '10.5' }, 'The total shade must be in half points, at most 10.'],
    [{ ...EMPTY_SHADE, homeMoneyLine: '5.5' }, 'Moneyline shades must be whole cents, at most 100.'],
    [{ ...EMPTY_SHADE, awayMoneyLine: '-101' }, 'Moneyline shades must be whole cents, at most 100.'],
    [{ ...EMPTY_SHADE, spread: 'abc' }, 'The spread shade must be in half points, at most 10.'],
    [EMPTY_SHADE, 'Enter at least one adjustment.'],
  ])('refuses %o', (entry, message) => {
    expect(toShadeRequest(7, entry)).toBe(message)
  })

  it('fills the form from a saved shade', () => {
    expect(toShadeEntry({ agentId: 7, spreadAdjustment: -0.5, homeMoneyLineAdjustment: null, awayMoneyLineAdjustment: 10, totalAdjustment: 1 }))
      .toEqual({ spread: '-0.5', homeMoneyLine: '', awayMoneyLine: '10', total: '1' })
    expect(toShadeEntry(null)).toEqual(EMPTY_SHADE)
  })

  it('describes the lines offered', () => {
    expect(describeLines(LINES)).toBe('Spread -3.5 · ML -150/+130 · Total 47.5')
    expect(describeLines({ ...LINES, offeringMoneyLine: false, offeringTotal: false })).toBe('Spread -3.5')
    expect(describeLines(null)).toBe('No lines posted')
  })

  it('explains failures', () => {
    expect(shadeErrorMessage(httpError(403))).toBe('You may shade only your own agent and the agents below it.')
    expect(shadeErrorMessage(httpError(422, 'Agent 9 does not exist in accounts-service'))).toBe('Agent 9 does not exist in accounts-service')
    expect(shadeErrorMessage(new Error('x'))).toBe('The shade could not be changed; please retry.')
  })
})
