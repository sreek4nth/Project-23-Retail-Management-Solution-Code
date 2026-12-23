// W5 slice 4 (W5-04): job receipts and the rejection log; the import commit sends an operation ID and shows the receipt.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import BulkJobsPage from './BulkJobsPage';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

let role = 'StoreManager';
vi.mock('../../auth/useAuth', () => ({ useAuth: () => ({ user: { role } }) }));
const svc = { list: vi.fn(), get: vi.fn() };
vi.mock('../../services/catalog/importService', async (orig) => ({
  ...(await orig<typeof import('../../services/catalog/importService')>()),
  bulkJobsService: { list: () => svc.list(), get: (id: string) => svc.get(id) },
}));
const post = vi.fn();
vi.mock('../../api/apiClient', () => ({ default: { post: (...a: unknown[]) => post(...a), get: vi.fn() } }));

let box: HTMLDivElement; let root: Root;
beforeEach(() => { box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box); svc.list.mockReset(); svc.get.mockReset(); post.mockReset(); role = 'StoreManager'; sessionStorage.clear(); });
afterEach(() => { act(() => root.unmount()); box.remove(); });
const flush = async () => { await act(async () => { await new Promise((r) => setTimeout(r, 0)); }); };
const job = (over: Record<string, unknown> = {}) => ({
  jobId: 'job-1-aaaa', kind: 'CatalogImport', status: 'Completed', requestedBy: 'Demo Manager', startedAt: '2026-12-23T08:00:00Z',
  finishedAt: '2026-12-23T08:00:01Z', durationMs: 1250, totalRows: 5, importedRows: 2, alreadyImportedRows: 0, conflictRows: 1,
  rejectedRows: 3, exportedRows: 0, fileName: 'synthetic.csv', scopeLabel: 'Whole catalog', error: null, ...over,
});

describe('Import / export jobs (W5 slice 4)', () => {
  it('lists the receipts and opens the rejection log with its reasons', async () => {
    svc.list.mockResolvedValue([job(), job({ jobId: 'job-2-bbbb', kind: 'CatalogExport', exportedRows: 4, rejectedRows: 0, fileName: null, scopeLabel: 'Stock of shops B1; cost left out' })]);
    svc.get.mockResolvedValue({ ...job(), rejections: [
      { rowNumber: 3, sku: 'SYN-DUP', productCode: 'SYN-P3', reason: "sku 'SYN-DUP' appears more than once in this file." },
      { rowNumber: 5, sku: 'SYN-EX', productCode: 'SYN-EX', reason: 'Differs from the saved item, not changed: selling_price' },
    ] });
    await act(async () => { root.render(<MemoryRouter><BulkJobsPage /></MemoryRouter>); });
    await flush();
    expect(box.textContent).toContain('2 imported · 0 already there · 3 not imported');
    expect(box.textContent).toContain('4 exported');
    expect(box.textContent).toContain('cost left out');
    expect(box.textContent).toContain('1.3 s');
    const btn = Array.from(box.querySelectorAll('button')).find((b) => b.textContent === 'Rejection log') as HTMLButtonElement;
    await act(async () => { btn.click(); });
    await flush();
    expect(svc.get).toHaveBeenCalledWith('job-1-aaaa');
    const log = box.querySelector('section[aria-label="Rejection log"]')!.textContent!;
    expect(log).toContain('appears more than once');
    expect(log).toContain('selling_price');
  });

  it('a cashier gets no jobs page', async () => {
    role = 'Cashier';
    await act(async () => { root.render(<MemoryRouter><BulkJobsPage /></MemoryRouter>); });
    expect(box.textContent).toContain('for an owner or a manager');
    expect(svc.list).not.toHaveBeenCalled();
  });

  it('the import commit sends an operation ID and the same ID again after a lost answer', async () => {
    const { importService } = await import('../../services/catalog/importService');
    const { UncertainResult } = await import('../../services/operations/operationKey');
    const request = { previewBatchId: 'p1', batchHash: 'h1', fileName: 'synthetic.csv', rows: [] };
    post.mockRejectedValueOnce(Object.assign(new Error('Network Error'), { isAxiosError: true }));
    await expect(importService.commit(request)).rejects.toBeInstanceOf(UncertainResult);
    post.mockResolvedValueOnce({ data: { jobId: 'job-1', importedRows: 2 } });
    const r = await importService.commit(request);
    expect(r.jobId).toBe('job-1');
    const keys = post.mock.calls.map((c) => (c[2] as { headers: Record<string, string> }).headers['Idempotency-Key']);
    expect(keys[0]).toBeTruthy();
    expect(keys[1]).toBe(keys[0]);
  });
});
