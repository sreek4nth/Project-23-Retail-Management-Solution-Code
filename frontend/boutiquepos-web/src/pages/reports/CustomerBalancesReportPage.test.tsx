// W4 slice 1 (NR-16; W4-01/W4-02): customer balances show each legal entity and the consolidated total
// (each ledger row counted once); choosing an entity asks the server for that entity only. Synthetic data.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import CustomerBalancesReportPage from './CustomerBalancesReportPage';
import type { CustomerBalancesReport } from '../../types/reports';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const getReport = vi.fn();
vi.mock('../../services/reports/reportsService', () => ({
  customerBalancesReportService: { getReport: (...a: unknown[]) => getReport(...a) },
}));
vi.mock('../../components/reports/ExportCsvButton', () => ({ default: () => null }));

const row = (postedBalance: number) => ({
  customerId: 'c1', name: 'Synthetic painter', mobileNumber: '9000000000', postedBalance, pendingAuthorized: 0, approvedLimit: null,
  overLimit: false, age0To30: postedBalance, age31To60: 0, age61To90: 0, age90Plus: 0, unagedBalance: 0,
});
const report = (over: Partial<CustomerBalancesReport>): CustomerBalancesReport => ({
  asOfUtc: '2026-12-22T10:00:00Z', basis: 'b', rows: [row(400)], totalPostedBalance: 400, totalPendingAuthorized: 0, ...over,
});

let root: Root;
let box: HTMLDivElement;
beforeEach(() => { getReport.mockReset(); box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box); });
afterEach(() => { act(() => root.unmount()); box.remove(); });

describe('CustomerBalancesReportPage per entity (W4 slice 1)', () => {
  it('shows each entity and the consolidated total, and filters by entity', async () => {
    getReport.mockImplementation((id?: string | null) => Promise.resolve(id === 'e-a'
      ? report({ rows: [row(500)], totalPostedBalance: 500, legalEntityId: 'e-a', entities: [] })
      : report({ entities: [{ legalEntityId: 'e-a', name: 'Synthetic Paints A', total: 500 }, { legalEntityId: 'e-b', name: 'Synthetic Paints B', total: -100 }] })));
    await act(async () => { root.render(<CustomerBalancesReportPage />); });
    const totals = box.querySelector('[data-testid="entity-totals"]')!;
    expect(totals.textContent).toContain('All entities (consolidated)₹400.00');
    expect(totals.textContent).toContain('Synthetic Paints A₹500.00');
    expect(totals.textContent).toContain('Synthetic Paints B₹-100.00');

    const a = Array.from(totals.querySelectorAll('button')).find(b => b.textContent?.startsWith('Synthetic Paints A'))!;
    await act(async () => { a.click(); });
    expect(getReport).toHaveBeenLastCalledWith('e-a');
    expect(a.getAttribute('aria-pressed')).toBe('true');
    // The consolidated chips stay visible while one entity is shown.
    expect(box.querySelector('[data-testid="entity-totals"]')!.textContent).toContain('All entities (consolidated)₹400.00');
  });

  it('shows no entity chips when there is only one entity', async () => {
    getReport.mockResolvedValue(report({ entities: [{ legalEntityId: 'e-a', name: 'Synthetic Paints A', total: 400 }] }));
    await act(async () => { root.render(<CustomerBalancesReportPage />); });
    expect(box.querySelector('[data-testid="entity-totals"]')).toBeNull();
  });
});
