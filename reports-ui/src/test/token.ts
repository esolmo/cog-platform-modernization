/** An unsigned token with these claims (the UI only decodes tokens; reports-service validates them). */
export function fakeToken(claims: Record<string, unknown>, expiresInSeconds = 3600): string {
  const encode = (value: unknown) =>
    btoa(String.fromCharCode(...new TextEncoder().encode(JSON.stringify(value))))
      .replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  const exp = Math.floor(Date.now() / 1000) + expiresInSeconds;
  return `${encode({ alg: 'HS256', typ: 'JWT' })}.${encode({ exp, ...claims })}.signature`;
}

export const AGENT_CLAIMS = {
  login_name: 'demomaster', user_type: 'Agent', domain_id: '42', role: 'MasterAgent',
  permission: ['Reports.View', 'Reports.Export'],
};

export const SUPERVISOR_CLAIMS = {
  login_name: 'supervisor1', user_type: 'Employee', role: 'Supervisor', permission: ['Reports.View', 'Reports.Export'],
};
