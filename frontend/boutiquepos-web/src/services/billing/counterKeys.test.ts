// W5.1-1 (POS-17): counter keys - defaults, collisions, reserved keys, saving only a valid set.
import { describe, it, expect, beforeEach } from 'vitest';
import { DEFAULT_COUNTER_KEYS, actionForKey, keyProblem, loadCounterKeys, saveCounterKeys, validateCounterKeys } from './counterKeys';

describe('counter keys (W5.1-1)', () => {
  beforeEach(() => localStorage.clear());

  it('the default keys are valid, one action per key', () => {
    expect(validateCounterKeys(DEFAULT_COUNTER_KEYS)).toEqual([]);
    expect(actionForKey(DEFAULT_COUNTER_KEYS, 'F9')).toBe('complete');
    expect(actionForKey(DEFAULT_COUNTER_KEYS, 'F8')).toBe('tender');
    expect(actionForKey(DEFAULT_COUNTER_KEYS, 'x')).toBeNull();
  });

  it('refuses a key used twice, browser keys and typing keys', () => {
    expect(validateCounterKeys({ ...DEFAULT_COUNTER_KEYS, hold: 'F9' }).join(' ')).toContain('F9 is used by both');
    expect(keyProblem('F5')).toContain('kept for the browser');
    expect(keyProblem('F12')).toContain('kept for the browser');
    expect(keyProblem('Ctrl+p')).toContain('kept for the browser');
    expect(keyProblem('a')).toContain('use F1-F10');
    expect(keyProblem('Shift+a')).toContain('use F1-F10');
    expect(keyProblem('Alt+h')).toBeNull();
    expect(keyProblem('Shift+F3')).toBeNull();
  });

  it('saves only a valid set; a broken or invalid saved set gives the defaults', () => {
    expect(saveCounterKeys({ ...DEFAULT_COUNTER_KEYS, hold: 'F9' }).length).toBeGreaterThan(0);
    expect(loadCounterKeys()).toEqual(DEFAULT_COUNTER_KEYS);
    expect(saveCounterKeys({ ...DEFAULT_COUNTER_KEYS, hold: 'Alt+h' })).toEqual([]);
    expect(loadCounterKeys().hold).toBe('Alt+h');
    localStorage.setItem('counterKeys.v1', '{not json');
    expect(loadCounterKeys()).toEqual(DEFAULT_COUNTER_KEYS);
    localStorage.setItem('counterKeys.v1', JSON.stringify({ hold: 'F5' }));
    expect(loadCounterKeys()).toEqual(DEFAULT_COUNTER_KEYS);
  });
});
