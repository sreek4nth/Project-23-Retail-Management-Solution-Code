// W6-1a (W6-01): the owner previews an opening-data file (nothing saved), sees the status of each row and the dues per
// business, imports only the New rows and gets a receipt; nobody else gets the page.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import OpeningImportPage from './OpeningImportPage';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

let role = 'BoutiqueOwner';
vi.mock('../../auth/useAuth', () => ({ useAuth: () => ({ user: { role } }) }));
const svc = { preview: vi.fn(), commit: vi.fn() };
vi.mock('../../services/openingImport/openingImportService', () => ({
  openingImportService: {
    preview: (...a: unknown[]) => svc.preview(...a),
    commit: (...a: unknown[]) => svc.commit(...a),
  },
}));

const preview = {
  kind: 'CustomerDues', batchHash: 'H1', totalRows: 2, newRows: 1, alreadyImportedRows: 0, conflictRows: 0, invalidRows: 1, duplicateRows: 0,
  entityTotals: [{ legalEntityId: 'e2', entityName: 'Synthetic B Traders', newRows: 1, newAmount: 800, alreadyImportedRows: 0, alreadyImportedAmount: 0 }],
  rows: [
    { rowNumber: 1, status: 'New', key: '9847000001', name: 'Synthetic Customer', entityName: 'Synthetic B Traders', amount: 800, messages: [] },
    { rowNumber: 2, status: 'Invalid', key: '9847000002', name: null, entityName: null, amount: null, messages: ['No active customer with mobile 9847000002.'] },
  ],
};

let box: HTMLDivElement; let root: Root;
beforeEach(() => { box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box); svc.preview.mockReset(); svc.commit.mockReset(); role = 'BoutiqueOwner'; });
afterEach(() => { act(() => root.unmount()); box.remove(); });
const flush = async () => { await act(async () => { await new Promise((r) => setTimeout(r, 0)); }); };
const button = (start: string) => Array.from(box.querySelectorAll('button')).find((b) => b.textContent?.startsWith(start)) as HTMLButtonElement;
const render = async () => { await act(async () => { root.render(<MemoryRouter><OpeningImportPage /></MemoryRouter>); }); };

describe('OpeningImportPage (W6-1a)', () => {
  it('previews without saving, shows rows and dues per business, then imports the new rows', async () => {
    svc.preview.mockResolvedValue(preview);
    svc.commit.mockResolvedValue({ ...preview, jobId: 'j1', importedRows: 1, rejectedRows: 1, durationMs: 5 });
    await render();
    const select = box.querySelector('select') as HTMLSelectElement;
    await act(async () => {
      Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, 'value')!.set!.call(select, 'CustomerDues');
      select.dispatchEvent(new Event('change', { bubbles: true }));
    });
    expect(box.textContent).toContain('mobile,shop_code,amount,as_of_date,reference');

    const input = box.querySelector('input[type="file"]') as HTMLInputElement;
    const csv = 'mobile,shop_code,amount,as_of_date\n9847000001,S2,800,01-12-2026\n9847000002,,10,2026-12-01\n';
    Object.defineProperty(input, 'files', { value: [{ name: 'dues.csv', text: async () => csv }] });
    await act(async () => { input.dispatchEvent(new Event('change', { bubbles: true })); });
    await flush();
    await act(async () => { button('Preview').click(); });
    await flush();
    expect(svc.preview).toHaveBeenCalledWith('CustomerDues', [
      { rowNumber: 1, mobile: '9847000001', shopCode: 'S2', amount: 800, asOfDate: '2026-12-01' },
      { rowNumber: 2, mobile: '9847000002', amount: 10, asOfDate: '2026-12-01' },
    ]);
    expect(box.textContent).toContain('Preview (nothing saved yet)');
    expect(box.textContent).toContain('Synthetic B Traders');
    expect(box.textContent).toContain('No active customer with mobile 9847000002.');
    expect(svc.commit).not.toHaveBeenCalled();

    await act(async () => { button('Import 1 new rows').click(); });
    await flush();
    expect(svc.commit).toHaveBeenCalledWith('CustomerDues', 'H1', 'dues.csv', expect.any(Array));
    expect(box.textContent).toContain('1 imported, 0 already there, 1 not imported');
  });

  it('is only for the owner', async () => {
    role = 'StoreManager';
    await render();
    expect(box.textContent).toContain('Only the owner can import opening data.');
    expect(box.querySelector('input[type="file"]')).toBeNull();
  });

  it('offers opening stock with its columns and calls the money a stock value (W6-1b)', async () => {
    svc.preview.mockResolvedValue({ ...preview, kind: 'OpeningStock' });
    await render();
    const select = box.querySelector('select') as HTMLSelectElement;
    await act(async () => {
      Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, 'value')!.set!.call(select, 'OpeningStock');
      select.dispatchEvent(new Event('change', { bubbles: true }));
    });
    expect(box.textContent).toContain('sku,shop_code,godown_code,quantity,unit_cost,as_of_date,reference');
    expect(box.textContent).toContain('Import the catalog first, without stock.');
    const input = box.querySelector('input[type="file"]') as HTMLInputElement;
    Object.defineProperty(input, 'files', { value: [{ name: 'stock.csv', text: async () => 'sku,quantity,unit_cost,as_of_date\nSYN-1,2,50,2026-12-01\n' }] });
    await act(async () => { input.dispatchEvent(new Event('change', { bubbles: true })); });
    await flush();
    await act(async () => { button('Preview').click(); });
    await flush();
    expect(svc.preview).toHaveBeenCalledWith('OpeningStock', [{ rowNumber: 1, sku: 'SYN-1', quantity: 2, unitCost: 50, asOfDate: '2026-12-01' }]);
    expect(box.textContent).toContain('New stock value');
  });
});
