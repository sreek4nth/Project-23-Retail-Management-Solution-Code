import { describe, it, expect } from 'vitest';
import { isPastDate, toExpiryTime } from './accessExpiry';

describe('access expiry', () => {
  it('an empty date means no expiry', () => {
    expect(toExpiryTime('')).toBeNull();
    expect(isPastDate('')).toBe(false);
  });

  it('access works until the end of the chosen day', () => {
    const end = new Date(toExpiryTime('2027-03-31')!);
    expect([end.getDate(), end.getHours(), end.getMinutes()]).toEqual([31, 23, 59]);
  });

  it('refuses yesterday but accepts today', () => {
    const now = new Date('2027-03-31T10:00:00');
    expect(isPastDate('2027-03-30', now)).toBe(true);
    expect(isPastDate('2027-03-31', now)).toBe(false);
  });
});