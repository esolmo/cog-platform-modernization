import { describe, it, expect } from 'vitest';
import { firstOpenPlayDate, parseUtc } from '../lib/playDate';

const draw2200 = { drawingDate: '2026-12-05T22:00:00', minutesToDraw: 5 };

describe('parseUtc', () => {
  it('reads a time without a zone as UTC', () => {
    expect(parseUtc('2026-12-05T22:00:00').toISOString()).toBe('2026-12-05T22:00:00.000Z');
  });

  it('keeps an explicit zone', () => {
    expect(parseUtc('2026-12-05T22:00:00Z').toISOString()).toBe('2026-12-05T22:00:00.000Z');
    expect(parseUtc('2026-12-05T22:00:00+02:00').toISOString()).toBe('2026-12-05T20:00:00.000Z');
  });
});

describe('firstOpenPlayDate', () => {
  it('is today while sales are open', () => {
    expect(firstOpenPlayDate(draw2200, new Date('2026-12-05T21:54:59Z'))).toBe('2026-12-05');
  });

  it('is tomorrow once sales have closed, before the draw', () => {
    expect(firstOpenPlayDate(draw2200, new Date('2026-12-05T21:55:00Z'))).toBe('2026-12-06');
  });

  it('is tomorrow after the draw, up to midnight UTC', () => {
    expect(firstOpenPlayDate(draw2200, new Date('2026-12-05T23:59:59Z'))).toBe('2026-12-06');
  });

  it('uses the UTC day, not the drawing date itself', () => {
    expect(firstOpenPlayDate(draw2200, new Date('2026-12-09T08:00:00Z'))).toBe('2026-12-09');
  });

  it('rolls over month ends', () => {
    expect(firstOpenPlayDate(draw2200, new Date('2026-12-31T22:30:00Z'))).toBe('2027-01-01');
  });

  it('handles a drawing just after midnight whose sales close the previous evening', () => {
    const draw0003 = { drawingDate: '2026-12-05T00:03:00Z', minutesToDraw: 10 };
    // Sales for today's 00:03 draw closed at 23:53 yesterday.
    expect(firstOpenPlayDate(draw0003, new Date('2026-12-05T00:00:00Z'))).toBe('2026-12-06');
    expect(firstOpenPlayDate(draw0003, new Date('2026-12-05T23:52:00Z'))).toBe('2026-12-06');
    // ...and tomorrow's closed at 23:53 today, so the next open one is the day after.
    expect(firstOpenPlayDate(draw0003, new Date('2026-12-05T23:54:00Z'))).toBe('2026-12-07');
  });
});
