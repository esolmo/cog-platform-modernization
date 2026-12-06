import { isAxiosError } from 'axios';

/** Codes meaning the chosen drawing is no longer on sale: the drawing list is out of date. */
const STALE_DRAWING_CODES = new Set(['SALES_CLOSED', 'DRAWING_EXPIRED', 'DRAWING_NOT_FOUND']);

const FALLBACK = 'Purchase failed. Please try again.';

/** lottery-service answers { error, code }; other failures (ProblemDetails, network) differ. */
function body(error: unknown): { error?: unknown; code?: unknown; title?: unknown } | undefined {
  if (!isAxiosError(error)) return undefined;
  const data: unknown = error.response?.data;
  return typeof data === 'object' && data !== null ? (data as Record<string, unknown>) : undefined;
}

/** The server's own explanation of a failed purchase, or a generic one. */
export function purchaseErrorMessage(error: unknown): string {
  const data = body(error);
  if (typeof data?.error === 'string' && data.error) return data.error;
  if (typeof data?.title === 'string' && data.title) return data.title;
  return FALLBACK;
}

/** True when the purchase failed because the drawing closed while the page was open. */
export function isStaleDrawingError(error: unknown): boolean {
  const code = body(error)?.code;
  return typeof code === 'string' && STALE_DRAWING_CODES.has(code);
}
