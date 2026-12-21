import { describe, it, expect } from 'vitest';
import { localTime, localizeUtcTimes } from './localTimeText';

describe('localizeUtcTimes (GAP-W1-036)', () => {
  it('shows UTC times in the audit text as local time', () => {
    const text = 'Support access for a@demo.test opened for 2 hour(s), until 2026-12-19 11:46 UTC. Reason: test';
    expect(localizeUtcTimes(text)).toBe(
      `Support access for a@demo.test opened for 2 hour(s), until ${localTime('2026-12-19T11:46:00Z')} (local time). Reason: test`);
  });

  it('leaves other text alone', () => {
    expect(localizeUtcTimes('Sale INV/26-27/0001 completed')).toBe('Sale INV/26-27/0001 completed');
  });
});
