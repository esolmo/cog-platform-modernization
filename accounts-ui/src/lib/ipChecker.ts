/** The legacy report's look-back periods, in days. */
export const IP_PERIODS: { days: number; label: string }[] = [
  { days: 2, label: 'Last 2 days' },
  { days: 7, label: 'Last 7 days' },
  { days: 14, label: 'Last 14 days' },
  { days: 28, label: 'Last 4 weeks' },
];

export const DEFAULT_IP_DAYS = 7;

/** A period from the address, or the default when it is not one of the report's. */
export function ipDays(value: string | null): number {
  const parsed = Number.parseInt(value ?? '', 10);
  return IP_PERIODS.some((p) => p.days === parsed) ? parsed : DEFAULT_IP_DAYS;
}

/** True when the search text is an IP address (v4 or v6) rather than a player's login. */
export function looksLikeIp(text: string): boolean {
  const value = text.trim();
  if (/^\d{1,3}(\.\d{1,3}){3}$/.test(value)) return value.split('.').every((part) => Number(part) <= 255);
  return value.includes(':') && /^[0-9a-f:.]+$/i.test(value);
}
