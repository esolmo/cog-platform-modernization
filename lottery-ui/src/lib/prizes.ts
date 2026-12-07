/** Bounds lottery-service enforces on a game's prize multipliers. */
export const MIN_PRIZE_MULTIPLIER = 1;
export const MAX_PRIZE_MULTIPLIER = 10000;

/** "100×", "87.5×". */
export function formatMultiplier(multiplier: number): string {
  return `${Number(multiplier.toFixed(2))}×`;
}

/** Why the entered multiplier cannot be saved, or null when it can. */
export function prizeMultiplierError(value: string, label: string): string | null {
  const text = value.trim();
  if (!/^\d+(\.\d{1,2})?$/.test(text)) return `${label} multiplier must be a number with at most 2 decimals.`;
  const multiplier = Number(text);
  if (multiplier < MIN_PRIZE_MULTIPLIER || multiplier > MAX_PRIZE_MULTIPLIER)
    return `${label} multiplier must be between ${MIN_PRIZE_MULTIPLIER} and ${MAX_PRIZE_MULTIPLIER}.`;
  return null;
}
