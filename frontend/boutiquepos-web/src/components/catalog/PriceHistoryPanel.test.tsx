import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { variantRateService } from '../../services/catalog/variantRateService';
import PriceHistoryPanel from './PriceHistoryPanel';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../../services/catalog/variantRateService', () => ({ variantRateService: { getPriceHistory: vi.fn() } }));

const history = {
  sold: [
    { date: '2026-12-17', invoiceNumber: 'INV-3', customerId: null, customerName: 'Walk-in', quantity: 2, unitPrice: 100, lineDiscountAmount: 0, taxInclusive: true },
    { date: '2026-12-15', invoiceNumber: 'INV-1', customerId: 'c1', customerName: 'Asha Traders', quantity: 2, unitPrice: 95, lineDiscountAmount: 5, taxInclusive: false },
  ],
  bought: [
    { date: '2026-12-16', source: 'Stock entry', reference: 'BILL-7', supplierId: 's2', supplierName: 'Supplier B', quantity: 6, unitCost: 52 },
    { date: '2026-12-13', source: 'Goods receipt', reference: 'GRN-1', supplierId: 's1', supplierName: 'Supplier A', quantity: 10, unitCost: 48 },
  ],
};

let root: Root;
let box: HTMLDivElement;
const button = (text: string) => Array.from(box.querySelectorAll('button')).find((b) => b.textContent === text)!;

beforeEach(async () => {
  vi.mocked(variantRateService.getPriceHistory).mockReset().mockResolvedValue({ data: history } as never);
  box = document.createElement('div');
  root = createRoot(box);
  await act(async () => root.render(<PriceHistoryPanel productId="p1" variantId="v1" sku="PR1-1L" onClose={() => {}} />));
});

afterEach(() => act(() => root.unmount()));

describe('PriceHistoryPanel', () => {
  it('shows what the item was sold and bought at', async () => {
    expect(variantRateService.getPriceHistory).toHaveBeenCalledWith('p1', 'v1', { customerId: undefined, supplierId: undefined });
    expect(box.textContent).toContain('₹100.00 incl. GST');
    expect(box.textContent).toContain('Walk-in');
    expect(box.textContent).toContain('GRN-1');
    expect(box.textContent).toContain('₹48.00');
  });

  it('shows only one customer after clicking the name, and all again after Show all', async () => {
    await act(async () => button('Asha Traders').click());
    expect(variantRateService.getPriceHistory).toHaveBeenLastCalledWith('p1', 'v1', { customerId: 'c1', supplierId: undefined });
    expect(box.textContent).toContain('Showing only Asha Traders');
    expect(box.textContent).not.toContain('Bought at');
    await act(async () => button('Show all').click());
    expect(variantRateService.getPriceHistory).toHaveBeenLastCalledWith('p1', 'v1', { customerId: undefined, supplierId: undefined });
  });

  it('shows only one supplier after clicking the name', async () => {
    await act(async () => button('Supplier A').click());
    expect(variantRateService.getPriceHistory).toHaveBeenLastCalledWith('p1', 'v1', { customerId: undefined, supplierId: 's1' });
    expect(box.textContent).not.toContain('Sold at');
  });
});
