/**
 * The signed-in user, read from the access token auth-service issued. The token is only decoded
 * here, never trusted: reports-service validates it and decides what each report may show.
 */

/** localStorage key of the access token (also read by src/api/reports.ts and the e2e specs). */
export const TOKEN_KEY = 'accessToken';

export type UserType = 'Agent' | 'Customer' | 'Employee' | 'Service' | 'Unknown';

export interface Session {
  loginName: string;
  userType: UserType;
  /** For an agent, its agent id (the token's domain_id). */
  domainId: number | null;
  roles: string[];
  permissions: string[];
  /** Expiry, in milliseconds since the epoch. */
  expiresAt: number;
}

const USER_TYPES: readonly UserType[] = ['Unknown', 'Agent', 'Customer', 'Employee', 'Service'];

/** The roles and permissions claims: one value is a string, several an array. */
function asList(value: unknown): string[] {
  if (Array.isArray(value)) return value.filter((v): v is string => typeof v === 'string');
  return typeof value === 'string' ? [value] : [];
}

function parseUserType(value: unknown): UserType {
  if (typeof value !== 'string') return 'Unknown';
  const byName = USER_TYPES.find((t) => t.toLowerCase() === value.toLowerCase());
  if (byName) return byName;
  const byNumber = Number(value);
  return Number.isInteger(byNumber) && byNumber > 0 && byNumber < USER_TYPES.length ? USER_TYPES[byNumber] : 'Unknown';
}

function decodePayload(token: string): Record<string, unknown> | null {
  const part = token.split('.')[1];
  if (!part) return null;
  try {
    const base64 = part.replace(/-/g, '+').replace(/_/g, '/').padEnd(Math.ceil(part.length / 4) * 4, '=');
    const json = new TextDecoder().decode(Uint8Array.from(atob(base64), (c) => c.charCodeAt(0)));
    const payload: unknown = JSON.parse(json);
    return payload !== null && typeof payload === 'object' ? (payload as Record<string, unknown>) : null;
  } catch {
    return null;
  }
}

/** The session a token describes, or null when it is not a token or has expired. */
export function decodeSession(token: string, now = Date.now()): Session | null {
  const payload = decodePayload(token);
  if (!payload || typeof payload.exp !== 'number') return null;
  const expiresAt = payload.exp * 1000;
  if (expiresAt <= now) return null;
  const domainId = Number(payload.domain_id);
  return {
    loginName: typeof payload.login_name === 'string' ? payload.login_name : '',
    userType: parseUserType(payload.user_type),
    domainId: payload.domain_id !== undefined && Number.isInteger(domainId) ? domainId : null,
    roles: asList(payload.role ?? payload['http://schemas.microsoft.com/ws/2008/06/identity/claims/role']),
    permissions: asList(payload.permission),
    expiresAt,
  };
}

export function readSession(now = Date.now()): Session | null {
  const token = localStorage.getItem(TOKEN_KEY);
  return token ? decodeSession(token, now) : null;
}

export function saveToken(token: string): void {
  localStorage.setItem(TOKEN_KEY, token);
}

export function clearSession(): void {
  localStorage.removeItem(TOKEN_KEY);
}

/** reports-service admits callers holding Reports.View or Reports.Export. */
export function canViewReports(session: Session): boolean {
  return session.permissions.includes('Reports.View') || session.permissions.includes('Reports.Export');
}

/** Agents read their own hierarchy: their agent id fills the report forms. */
export function ownAgentId(session: Session | null): number | null {
  return session?.userType === 'Agent' ? session.domainId : null;
}
