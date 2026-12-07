import { describe, it, expect } from 'vitest';
import { accountLoginName } from '../lib/loginName';

describe('accountLoginName', () => {
  it.each(['abc', 'demomaster', 'ag_1.b-2', '  player01  '])('accepts %j', (name) => {
    expect(accountLoginName.safeParse(name).success).toBe(true);
  });

  it.each(['', 'ab', 'elevenchars', 'has space', 'bad;name'])('refuses %j', (name) => {
    expect(accountLoginName.safeParse(name).success).toBe(false);
  });

  it('trims what it accepts', () => {
    expect(accountLoginName.parse('  player01  ')).toBe('player01');
  });
});
