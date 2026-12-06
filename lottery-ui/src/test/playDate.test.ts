import { describe, it, expect } from 'vitest';
import { drawingPlayDate, formatDrawingTime, parseUtc } from '../lib/playDate';

describe('parseUtc', () => {
  it('reads a time without a zone as UTC', () => {
    expect(parseUtc('2026-12-05T22:00:00').toISOString()).toBe('2026-12-05T22:00:00.000Z');
  });

  it('keeps an explicit zone', () => {
    expect(parseUtc('2026-12-05T22:00:00Z').toISOString()).toBe('2026-12-05T22:00:00.000Z');
    expect(parseUtc('2026-12-05T22:00:00+02:00').toISOString()).toBe('2026-12-05T20:00:00.000Z');
  });
});

describe('drawingPlayDate', () => {
  it("is the drawing's own UTC day", () => {
    expect(drawingPlayDate({ drawingDate: '2026-12-09T22:00:00' })).toBe('2026-12-09');
  });

  it('uses the UTC day when the time carries an offset', () => {
    // 23:30 at UTC-03:00 is 02:30 the next day in UTC.
    expect(drawingPlayDate({ drawingDate: '2026-12-31T23:30:00-03:00' })).toBe('2027-01-01');
  });
});

describe('formatDrawingTime', () => {
  it('shows the UTC time whatever the browser zone', () => {
    const text = formatDrawingTime({ drawingDate: '2026-12-09T22:00:00' });
    expect(text).toMatch(/UTC$/);
    expect(text).toMatch(/10:00|22:00/);
  });
});
