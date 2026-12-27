// W5.1-3 (W5.1-03): the admin centre finds a record by its ID and shows the corrective action; for a sale whose
// result was not recorded it checks the bill by the same ID; it shows measured server and counter times without a target.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const get = vi.fn();
vi.mock('../../api/apiClient', () => ({ default: { get: (...a: unknown[]) => get(...a), post: vi.fn() } }));
vi.mock('../../auth/useAuth', () => ({ useAuth: () => ({ user: { userId: 'm1', fullName: 'Demo Manager', role: 'StoreManager' } }) }));

import AdminCentrePage, { correctiveAction } from './AdminCentrePage';
import { clearPerf, recordPerf } from '../../services/operations/perfLog';

const op = (status: string, extra: Record<string, unknown> = {}) => ({
  operationKey: 'key-123', operationType: 'CompleteSale', typeName: 'Sale', status, guidance: '', startedAt: '2026-12-24T00:00:00Z',
  lastAttemptAt: '2026-12-24T00:00:00Z', attemptCount: 1, userId: 'u', approvals: [], ...extra,
});

let box: HTMLDivElement; let root: Root;
const flush = async () => { for (let i = 0; i < 5; i++) await act(async () => { await new Promise((r) => setTimeout(r, 0)); }); };
const q = (id: string) => box.querySelector(`[data-testid="${id}"]`) as HTMLElement | null;

beforeEach(() => {
  clearPerf(); get.mockReset();
  box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box);
});
afterEach(() => { act(() => root.unmount()); box.remove(); window.history.replaceState(null, '', '/'); });

describe('admin centre (W5.1-3)', () => {
  it('corrective action by status', () => {
    expect(correctiveAction(op('Posted') as never)).toContain('do not enter it again');
    expect(correctiveAction(op('Failed', { errorMessage: 'Out of stock' }) as never)).toContain('Out of stock');
    expect(correctiveAction(op('Pending') as never)).toContain('Check again in a minute');
    expect(correctiveAction(op('Uncertain') as never)).toContain('never posted twice');
    expect(correctiveAction(op('Uncertain', { operationType: 'ProcessReturn' }) as never)).toContain('safe to send it again with the same ID');
  });

  it('finds a sale whose result was not recorded and checks the bill by the same ID; shows times without a target', async () => {
    recordPerf('scanToCart', 120, true);
    window.history.replaceState(null, '', '/admin/centre?key=key-123');
    get.mockImplementation((url: string, cfg?: { params?: Record<string, unknown> }) => {
      if (url === '/operations' && cfg?.params?.search === 'key-123') return Promise.resolve({ data: { items: [op('Uncertain')], totalCount: 1 } });
      if (url === '/operations') return Promise.resolve({ data: { items: [], totalCount: cfg?.params?.status === 'Failed' ? 2 : 0 } });
      if (url === '/operations/timings') return Promise.resolve({ data: { from: '', to: '', truncated: false, limitedToYourShops: true,
        basis: 'Server time.', target: 'No approved target: times are recorded only (GAP-W5-002, DEC-10).',
        rows: [{ operationType: 'CompleteSale', typeName: 'Sale', attempts: 21, posted: 20, failed: 1, pending: 0, uncertain: 0, retried: 0, timed: 21, p50Ms: 1000, p95Ms: 1900, maxMs: 2000 }] } });
      if (url === '/system/build') return Promise.resolve({ data: { revision: '450bc55195be4c93bd8bb36383100daf04e11636', environment: 'Development' } });
      if (url === '/sales/by-idempotency-key/key-123') return Promise.resolve({ data: { saleId: 's1', invoiceNumber: 'INV/26-27/0009' } });
      return Promise.reject(new Error('unexpected ' + url));
    });
    await act(async () => { root.render(<MemoryRouter><AdminCentrePage /></MemoryRouter>); });
    await flush();

    expect(q('admin-find-status')?.textContent).toBe('Uncertain');
    expect(q('admin-attention')?.textContent).toContain('Failed 2');
    expect(q('admin-timings')?.textContent).toContain('1.90 s');
    expect(box.textContent).toContain('No approved target');
    expect(box.textContent).toContain('Only your shops are included.');
    expect(q('admin-local-times')?.textContent).toContain('120 ms');
    expect(q('admin-build')?.textContent).toContain('450bc55195be');
    expect(q('admin-build')?.textContent).toContain('Development');

    await act(async () => { (q('admin-check-bill') as HTMLButtonElement).click(); });
    await flush();
    expect(q('admin-bill-check')?.textContent).toContain('invoice INV/26-27/0009');
  });

  it('says when no operation with the ID is visible', async () => {
    window.history.replaceState(null, '', '/admin/centre?key=nope');
    get.mockImplementation((url: string) => url === '/operations/timings'
      ? Promise.reject(Object.assign(new Error('403'), { isAxiosError: true, response: { status: 403, data: { error: 'Only an owner or manager can see posting times.' } } }))
      : Promise.resolve({ data: { items: [], totalCount: 0 } }));
    await act(async () => { root.render(<MemoryRouter><AdminCentrePage /></MemoryRouter>); });
    await flush();
    expect(q('admin-find-none')).not.toBeNull();
    expect(box.textContent).toContain('Only an owner or manager can see posting times.');
    expect(q('admin-build')?.textContent).toContain('could not be read');
  });
});
