// ENH-31: Current Stock can be filtered by category and brand (and "No brand"); the variant count, units and the
// stock value total follow the filter; Clear filters shows everything again.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const get = vi.fn();
vi.mock('../../api/apiClient', () => ({ default: { get: (...a: unknown[]) => get(...a) } }));

import CurrentStockPage from './CurrentStockPage';

const row = (sku: string, name: string, cat: [string, string], brand: [string, string] | null, qty: number, cost: number) => ({
  inventoryStockId: 'i-' + sku, productVariantId: 'v-' + sku, productName: name, sku,
  categoryId: cat[0], categoryName: cat[1], brandId: brand?.[0] ?? null, brandName: brand?.[1] ?? null,
  quantityOnHand: qty, costPrice: cost, inventoryValue: qty * cost, totalValue: qty * cost, lastUpdatedAt: '2027-01-01T08:00:00Z',
});
const ITEMS = [
  row('EMU-20L', 'Synthetic emulsion 20L', ['c-paint', 'Paints'], ['b-syn', 'Synthetic Colours'], 125, 1800),
  row('PRA-1L', 'Synthetic enamel 1L', ['c-paint', 'Paints'], ['b-dem', 'Demo Brand'], 87, 1000),
  row('PUT-40', 'Wall putty 40kg', ['c-putty', 'Putty'], null, 107, 500),
];

let box: HTMLDivElement; let root: Root;
const tick = async () => { await act(async () => { await new Promise((r) => setTimeout(r, 0)); }); };
const q = (id: string) => box.querySelector(`[data-testid="${id}"]`) as HTMLElement;
const pick = async (id: string, value: string) => {
  const sel = q(id) as HTMLSelectElement;
  await act(async () => {
    Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, 'value')!.set!.call(sel, value);
    sel.dispatchEvent(new Event('change', { bubbles: true }));
  });
};
const rows = () => Array.from(box.querySelectorAll('tbody tr')).map((tr) => tr.textContent ?? '');

beforeEach(async () => {
  get.mockReset();
  get.mockResolvedValue({ data: ITEMS });
  box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box);
  await act(async () => { root.render(<MemoryRouter><CurrentStockPage /></MemoryRouter>); });
  await tick();
});
afterEach(() => { act(() => root.unmount()); box.remove(); });

describe('Current Stock filters (ENH-31)', () => {
  it('lists categories and brands from the stock, with No brand', () => {
    const cats = Array.from((q('stock-filter-category') as HTMLSelectElement).options).map((o) => o.textContent);
    const brands = Array.from((q('stock-filter-brand') as HTMLSelectElement).options).map((o) => o.textContent);
    expect(cats).toEqual(['All categories', 'Paints', 'Putty']);
    expect(brands).toEqual(['All brands', 'Demo Brand', 'Synthetic Colours', 'No brand']);
    expect(rows()).toHaveLength(3);
    expect(q('stock-filter-total').textContent).toBe('Total: ₹3,65,500.00');
  });

  it('filters by category and by brand, and the total follows', async () => {
    await pick('stock-filter-category', 'c-paint');
    expect(rows()).toHaveLength(2);
    expect(q('stock-filter-count').textContent).toBe('2 variants · 212 units (filtered)');
    expect(q('stock-filter-total').textContent).toBe('Total (filtered): ₹3,12,000.00');

    await pick('stock-filter-brand', 'b-syn');
    expect(rows()).toHaveLength(1);
    expect(rows()[0]).toContain('Synthetic emulsion 20L');
    expect(q('stock-filter-total').textContent).toBe('Total (filtered): ₹2,25,000.00');

    await pick('stock-filter-category', '');
    await pick('stock-filter-brand', '__none__');
    expect(rows()).toHaveLength(1);
    expect(rows()[0]).toContain('Wall putty 40kg');
    expect(q('stock-filter-total').textContent).toBe('Total (filtered): ₹53,500.00');

    const clear = Array.from(box.querySelectorAll('button')).find((b) => b.textContent === 'Clear filters')!;
    await act(async () => { clear.click(); });
    expect(rows()).toHaveLength(3);
    expect(q('stock-filter-total').textContent).toBe('Total: ₹3,65,500.00');
  });
});
