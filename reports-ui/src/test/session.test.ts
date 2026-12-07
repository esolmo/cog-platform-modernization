import { describe, it, expect, beforeEach } from 'vitest';
import { canViewReports, clearSession, decodeSession, ownAgentId, readSession, saveToken } from '../lib/session';
import { AGENT_CLAIMS, SUPERVISOR_CLAIMS, fakeToken } from './token';

describe('session', () => {
  beforeEach(() => localStorage.clear());

  it('reads an agent token: login, type, agent id, roles and permissions', () => {
    const session = decodeSession(fakeToken(AGENT_CLAIMS));

    expect(session).toMatchObject({
      loginName: 'demomaster', userType: 'Agent', domainId: 42, roles: ['MasterAgent'],
      permissions: ['Reports.View', 'Reports.Export'],
    });
    expect(ownAgentId(session)).toBe(42);
    expect(canViewReports(session!)).toBe(true);
  });

  it('gives staff no agent id, and reads a numeric user type and the long role claim', () => {
    const session = decodeSession(fakeToken({
      ...SUPERVISOR_CLAIMS, role: undefined, user_type: '3',
      'http://schemas.microsoft.com/ws/2008/06/identity/claims/role': ['Supervisor', 'ReadOnly'],
    }));

    expect(session).toMatchObject({ userType: 'Employee', domainId: null, roles: ['Supervisor', 'ReadOnly'] });
    expect(ownAgentId(session)).toBeNull();
  });

  it('refuses expired tokens and things that are not tokens', () => {
    expect(decodeSession(fakeToken(AGENT_CLAIMS, -1))).toBeNull();
    expect(decodeSession('not-a-token')).toBeNull();
    expect(decodeSession('a.%%%.c')).toBeNull();
    expect(decodeSession(fakeToken({ login_name: 'x' }).replace(/^[^.]+\.[^.]+/, 'e30.e30'))).toBeNull(); // no exp
  });

  it('says who may view reports', () => {
    expect(canViewReports(decodeSession(fakeToken({ ...AGENT_CLAIMS, permission: 'Reports.Export' }))!)).toBe(true);
    expect(canViewReports(decodeSession(fakeToken({ login_name: 'betmaker1', permission: ['Wagers.Create'] }))!)).toBe(false);
  });

  it('keeps the token in localStorage until signed out', () => {
    saveToken(fakeToken(AGENT_CLAIMS));
    expect(readSession()?.loginName).toBe('demomaster');

    clearSession();
    expect(readSession()).toBeNull();
  });
});
