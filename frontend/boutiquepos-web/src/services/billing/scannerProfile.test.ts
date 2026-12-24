// W5.1-2a (HW-02, HW-04): scanner profile - prefix / suffix, end key, repeat reads.
import { describe, it, expect } from 'vitest';
import { RepeatFilter, cleanScan, endsCode, fromDevice } from './scannerProfile';

describe('scanner profile (W5.1-2a)', () => {
  it('removes only a prefix / suffix that is there; no profile changes nothing', () => {
    expect(cleanScan(' ]C1SYN-EM1 ', { prefix: ']C1' })).toBe('SYN-EM1');
    expect(cleanScan('SYN-EM1', { prefix: ']C1' })).toBe('SYN-EM1');
    expect(cleanScan('SYN-EM1#', { suffix: '#' })).toBe('SYN-EM1');
    expect(cleanScan(' SYN-EM1 ', null)).toBe('SYN-EM1');
  });

  it('Enter always ends a code; Tab only when the scanner sends Tab', () => {
    expect(endsCode('Enter', null)).toBe(true);
    expect(endsCode('Tab', null)).toBe(false);
    expect(endsCode('Tab', { terminator: 'Tab' })).toBe(true);
  });

  it('drops a repeat read inside the window only; a deliberate repeat after it is kept; window 0 drops nothing', () => {
    const f = new RepeatFilter(80);
    expect(f.accept('A', 1000)).toBe(true);
    expect(f.accept('A', 1040)).toBe(false);   // scanner sent it twice
    expect(f.accept('A', 1500)).toBe(true);    // person scanned it again
    expect(f.accept('B', 1510)).toBe(true);    // another code
    expect(f.accept('A', 1520)).toBe(true);
    const off = new RepeatFilter(0);
    expect(off.accept('A', 1)).toBe(true);
    expect(off.accept('A', 2)).toBe(true);
  });

  it('reads a device profile', () => {
    expect(fromDevice(null)).toBeNull();
    expect(fromDevice({ scannerPrefix: ']C1', scannerTerminator: 'Tab', duplicateWindowMs: 60, alias: 'S1', version: 2 }))
      .toMatchObject({ prefix: ']C1', terminator: 'Tab', duplicateWindowMs: 60, alias: 'S1', version: 2 });
  });
});
