import { describe, it, expect } from 'vitest';
import { apiErrorMessage } from '../lib/apiError';
import { useAuthStore } from '../store/authStore';
import { httpError } from './helpers';

describe('apiErrorMessage', () => {
  it('prefers admin-service\'s { error } reason', () => {
    expect(apiErrorMessage(httpError(409, { error: 'Taken', title: 'Conflict' }), 'fallback')).toBe('Taken');
  });

  it('reads a ProblemDetails title from model validation', () => {
    expect(apiErrorMessage(httpError(400, { title: 'One or more validation errors occurred.' }), 'fallback'))
      .toBe('One or more validation errors occurred.');
  });

  it('explains a role refusal, which has no body', () => {
    expect(apiErrorMessage(httpError(403, null), 'fallback')).toBe('You are not allowed to make this change.');
  });

  it.each([
    ['a 500 without a reason', httpError(500)],
    ['a network failure', new Error('Network Error')],
    ['something that is not an error', 'boom'],
  ])('falls back for %s', (_case, error) => {
    expect(apiErrorMessage(error, 'Not saved.')).toBe('Not saved.');
  });
});

describe('hasPermission', () => {
  it('is false when nobody is signed in', () => {
    useAuthStore.getState().clearAuth();
    expect(useAuthStore.getState().hasPermission('Admin.Users')).toBe(false);
  });
});
