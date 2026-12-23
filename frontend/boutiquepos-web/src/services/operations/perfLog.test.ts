// W5.1-3 (POS-18): counter times with nearest-rank p50 / p95; failures counted apart; bounded.
import { describe, it, expect, beforeEach } from 'vitest';
import { clearPerf, nearestRank, perfStats, recordPerf, timed } from './perfLog';

describe('counter times (W5.1-3)', () => {
  beforeEach(() => clearPerf());

  it('p50 / p95 / slowest over successful samples, failures counted', () => {
    for (let i = 1; i <= 20; i++) recordPerf('scanToCart', i * 10, true);
    recordPerf('scanToCart', 5000, false);
    const s = perfStats().find((x) => x.kind === 'scanToCart')!;
    expect(s).toMatchObject({ count: 21, failed: 1, p50: 100, p95: 190, max: 200 });
    expect(perfStats().find((x) => x.kind === 'lookup')).toMatchObject({ count: 0, p50: null });
    expect(nearestRank([], 95)).toBeNull();
  });

  it('keeps at most 500 per kind, and timed() records a failure and passes the error on', async () => {
    for (let i = 0; i < 520; i++) recordPerf('lookup', 1, true);
    expect(perfStats().find((x) => x.kind === 'lookup')!.count).toBe(500);
    await expect(timed('posting', () => Promise.reject(new Error('lost')))).rejects.toThrow('lost');
    expect(perfStats().find((x) => x.kind === 'posting')).toMatchObject({ count: 1, failed: 1 });
  });
});
