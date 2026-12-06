import type { DrawingDetail } from '../api/lottery';

/**
 * lottery-service stores drawing times in UTC but may send them without a zone
 * ("2026-12-05T22:00:00"); read those as UTC rather than as browser-local time.
 */
export function parseUtc(value: string): Date {
  return /(?:[zZ]|[+-]\d{2}:?\d{2})$/.test(value) ? new Date(value) : new Date(`${value}Z`);
}

/**
 * The play date (yyyy-MM-dd, UTC) for a drawing: the day it is drawn. Each drawing is one
 * dated draw, and lottery-service lists only those still on sale, so this day is open.
 */
export function drawingPlayDate(drawing: Pick<DrawingDetail, 'drawingDate'>): string {
  return parseUtc(drawing.drawingDate).toISOString().slice(0, 10);
}

/** The drawing's time for display, in UTC like the play date. */
export function formatDrawingTime(drawing: Pick<DrawingDetail, 'drawingDate'>): string {
  return parseUtc(drawing.drawingDate).toLocaleString(undefined, {
    timeZone: 'UTC',
    dateStyle: 'medium',
    timeStyle: 'short',
  }) + ' UTC';
}
