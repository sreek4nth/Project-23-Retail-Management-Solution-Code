// W5.1-3 (W5.1-03; POS-18): times measured on this counter (this browser session): item lookup, scan-to-cart and
// bill posting as the cashier waits for them (network included). Kept in sessionStorage, at most 500 per kind,
// with no customer data. Shown in the admin centre with p50 / p95. No target is applied (none approved).
export type PerfKind = 'lookup' | 'scanToCart' | 'posting';

export interface PerfSample { ms: number; ok: boolean; at: number }
export interface PerfStats { kind: PerfKind; count: number; failed: number; p50: number | null; p95: number | null; max: number | null }

const KEY = 'counterPerf.v1';
const MAX = 500;

type Store = Partial<Record<PerfKind, PerfSample[]>>;

function read(): Store {
  try { const raw = window.sessionStorage.getItem(KEY); return raw ? (JSON.parse(raw) as Store) : {}; } catch { return {}; }
}

export function recordPerf(kind: PerfKind, ms: number, ok: boolean): void {
  try {
    const store = read();
    const list = [...(store[kind] ?? []), { ms: Math.max(0, Math.round(ms)), ok, at: Date.now() }].slice(-MAX);
    window.sessionStorage.setItem(KEY, JSON.stringify({ ...store, [kind]: list }));
  } catch { /* measurement only */ }
}

/** Nearest-rank percentile (the same rule as the server). */
export function nearestRank(sorted: number[], p: number): number | null {
  if (sorted.length === 0) return null;
  const rank = Math.ceil((p / 100) * sorted.length);
  return sorted[Math.min(Math.max(rank, 1), sorted.length) - 1];
}

export function perfStats(): PerfStats[] {
  const store = read();
  return (['lookup', 'scanToCart', 'posting'] as PerfKind[]).map((kind) => {
    const list = store[kind] ?? [];
    const ok = list.filter((s) => s.ok).map((s) => s.ms).sort((a, b) => a - b);
    return { kind, count: list.length, failed: list.length - ok.length, p50: nearestRank(ok, 50), p95: nearestRank(ok, 95), max: ok.length ? ok[ok.length - 1] : null };
  });
}

export function clearPerf(): void {
  try { window.sessionStorage.removeItem(KEY); } catch { /* nothing kept */ }
}

/** Times a promise and records it; the result or error is passed on unchanged. */
export async function timed<T>(kind: PerfKind, run: () => Promise<T>, isOk: (r: T) => boolean = () => true): Promise<T> {
  const start = performance.now();
  try {
    const r = await run();
    recordPerf(kind, performance.now() - start, isOk(r));
    return r;
  } catch (e) {
    recordPerf(kind, performance.now() - start, false);
    throw e;
  }
}
