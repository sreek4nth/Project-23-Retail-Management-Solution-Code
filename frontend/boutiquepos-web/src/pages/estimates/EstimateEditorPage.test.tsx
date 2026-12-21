// W2 slice 6a (NR-08, NR-09): the estimate page shows the server's priced lines, saves from the
// loaded version, and "Copy" makes a new estimate without changing the original.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import EstimateEditorPage, { toInput, toLines } from './EstimateEditorPage';
import type { Estimate } from '../../types/estimates';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const original: Estimate = {
  estimateId: 'e2', estimateNumber: 'EST/26-27/0002', status: 'Draft', originEstimateId: 'e1', originEstimateNumber: 'EST/26-27/0001',
  customerName: 'Demo customer', subTotal: 5490, taxableTotal: 4652.54, gstTotal: 837.46, grandTotal: 5490, version: 3,
  createdAt: '2026-12-21T10:00:00Z',
  lines: [
    { lineId: 'l1', lineNumber: 1, productVariantId: 'v1', productId: 'p1', productName: 'Interior emulsion', sku: 'EMU-WHT',
      quantity: 40, unitPrice: 120, unitId: 'tin', enteredUnitCode: 'TIN', enteredUnitFactor: 20, enteredQuantity: 2,
      gstRate: 18, taxInclusive: true, taxableAmount: 4067.8, gstAmount: 732.2, lineTotal: 4800 },
    { lineId: 'l2', lineNumber: 2, productVariantId: 'v2', productId: 'p2', productName: 'Paint brush 4 inch', sku: 'BRUSH-4',
      quantity: 3, unitPrice: 230, rateSlot: 2, rateName: 'Rate 2', gstRate: 18, taxInclusive: true, taxableAmount: 584.75, gstAmount: 105.25, lineTotal: 690 },
  ],
};

const update = vi.fn();
const clone = vi.fn();
let current: Estimate = original;
vi.mock('../../services/estimates/estimatesService', () => ({
  ESTIMATE_STATUS_TEXT: { Draft: 'Draft', PartlyConverted: 'Partly converted', Converted: 'Converted', Cancelled: 'Cancelled' },
  estimatesService: {
    get: () => Promise.resolve({ data: current }),
    update: (...a: unknown[]) => update(...a),
    clone: (...a: unknown[]) => clone(...a),
    create: vi.fn(), cancel: vi.fn(), list: vi.fn(),
  },
}));
vi.mock('../../services/settings/settingsService', () => ({ settingsService: { getEffective: () => Promise.resolve({ data: [] }) } }));
vi.mock('../../auth/useAuth', () => ({ useAuth: () => ({ user: { role: 'BoutiqueOwner' } }) }));
vi.mock('../../shop/ShopContext', () => ({ useShop: () => ({ scope: { allShops: true, shops: [] }, currentShop: null }) }));
vi.mock('../../components/billing/ProductSearchPanel', () => ({ default: () => null }));
vi.mock('../../components/catalog/ItemUnitSelect', () => ({ default: () => null }));

let root: Root;
let box: HTMLDivElement;
beforeEach(() => { current = original; sessionStorage.clear(); update.mockReset(); clone.mockReset(); box = document.createElement('div'); root = createRoot(box); });
afterEach(() => act(() => root.unmount()));

async function open() {
  await act(async () => {
    root.render(<MemoryRouter initialEntries={['/estimates/e2']}><Routes>
      <Route path="/estimates/:id" element={<EstimateEditorPage />} />
      <Route path="/billing/pos" element={<p>POS screen</p>} />
    </Routes></MemoryRouter>);
  });
}
const button = (text: string) => Array.from(box.querySelectorAll('button')).find((b) => b.textContent === text)!;

describe('EstimateEditorPage (W2 slice 6a)', () => {
  it('shows status, version, origin and the server prices', async () => {
    await open();
    expect(box.querySelector('[data-testid="estimate-status"]')!.textContent).toContain('Draft · version 3 · copied from EST/26-27/0001');
    expect(box.querySelector('[data-testid="estimate-line-EMU-WHT"]')!.textContent).toContain('₹4,800.00');
    expect(box.querySelector('[data-testid="estimate-total"]')!.textContent).toContain('₹5,490.00');
  });

  it('saves from the loaded version with units and rates', async () => {
    update.mockResolvedValue({ data: { ...original, version: 4 } });
    await open();
    await act(async () => button('Save estimate').click());
    expect(update).toHaveBeenCalledWith('e2', expect.objectContaining({
      expectedVersion: 3,
      lines: [
        { productVariantId: 'v1', quantity: 40, unitId: 'tin', enteredQuantity: 2, rateSlot: undefined },
        { productVariantId: 'v2', quantity: 3, unitId: undefined, enteredQuantity: undefined, rateSlot: 2 },
      ],
    }));
  });

  it('Copy asks the server for a new estimate and says the original is unchanged', async () => {
    clone.mockResolvedValue({ data: { ...original, estimateId: 'e3', estimateNumber: 'EST/26-27/0003', version: 1, originEstimateId: 'e2', originEstimateNumber: 'EST/26-27/0002' } });
    await open();
    await act(async () => button('Copy').click());
    expect(clone).toHaveBeenCalledWith('e2');
    expect(box.textContent).toContain('Copied to EST/26-27/0003. The original EST/26-27/0002 is unchanged.');
  });

  // W2 slice 6b (NR-09): only open lines can be ticked; billed lines show their invoice.
  it('sends only the ticked open lines to billing and shows billed lines', async () => {
    current = { ...original, status: 'PartlyConverted', lines: [
      { ...original.lines[0], convertedSaleId: 's1', convertedInvoiceNumber: 'INV/26-27/0009' },
      original.lines[1],
    ] };
    await open();
    expect(box.querySelector('[data-testid="billed-EMU-WHT"]')!.textContent).toBe('Billed: INV/26-27/0009');
    expect(box.querySelector('[aria-label="Bill EMU-WHT"]')).toBeNull();
    expect(button('Bill selected lines (0)').disabled).toBe(true);
    await act(async () => box.querySelector<HTMLInputElement>('[aria-label="Bill BRUSH-4"]')!.click());
    await act(async () => button('Bill selected lines (1)').click());
    const handoff = JSON.parse(sessionStorage.getItem('p23.estimateToBill')!);
    expect(handoff.estimateNumber).toBe('EST/26-27/0002');
    expect(handoff.lines.map((l: { lineId: string }) => l.lineId)).toEqual(['l2']);
    expect(box.textContent).toContain('POS screen');
  });

  it('a saved line goes back to the same request', () => {
    expect(toInput(toLines(original))[0]).toEqual({ productVariantId: 'v1', quantity: 40, unitId: 'tin', enteredQuantity: 2, rateSlot: undefined });
  });
});
