import type { DrawingDetail } from '../api/lottery';

const MINUTE_MS = 60_000;
const DAY_MS = 24 * 60 * MINUTE_MS;

/**
 * lottery-service stores drawing times in UTC but may send them without a zone
 * ("2026-12-05T22:00:00"); read those as UTC rather than as browser-local time.
 */
export function parseUtc(value: string): Date {
  return /(?:[zZ]|[+-]\d{2}:?\d{2})$/.test(value) ? new Date(value) : new Date(`${value}Z`);
}

/**
 * The first day (yyyy-MM-dd, UTC) on which this drawing still sells tickets. A drawing
 * recurs daily at its drawingDate's UTC time of day and sales close minutesToDraw minutes
 * earlier; lottery-service applies the same rule and answers SALES_CLOSED otherwise.
 */
export function firstOpenPlayDate(
  drawing: Pick<DrawingDetail, 'drawingDate' | 'minutesToDraw'>,
  now: Date,
): string {
  const draw = parseUtc(drawing.drawingDate);
  const drawTimeOfDay =
    ((draw.getUTCHours() * 60 + draw.getUTCMinutes()) * 60 + draw.getUTCSeconds()) * 1000;
  const salesCloseOffset = drawTimeOfDay - drawing.minutesToDraw * MINUTE_MS;

  let day = Date.UTC(now.getUTCFullYear(), now.getUTCMonth(), now.getUTCDate());
  while (day + salesCloseOffset <= now.getTime()) day += DAY_MS;
  return new Date(day).toISOString().slice(0, 10);
}
