// ENH-31b: Stock by place filters by category and brand on the server (the list is paged): choosing a category or
// brand asks the server again from page 1; "No brand" asks for items without a brand; rows show category and brand.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import StockByPlacePage from './StockByPlacePage';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const stockAt = vi.fn();
vi.mock('../../services/stock/stockPlacesService', async (importOriginal) => {
  const real = await importOriginal<typeof import('../../services/stock/stockPlacesService')>();
  return {
    ...real,
    stockPlacesService: {
      places: () => Promise.resolve({ data: [
        { kind: 'Shop', locationId: 's1', shopId: 's1', code: 'S1', name: 'Main shop', label: 'S1 – Main shop', isDefault: true },
      ] }),
      stockAt: (...a: unknown[]) => stockAt(...a),
    },
  };
});

const answer = (items: unknown[]) => ({ data: {
  place: {}, page: 1, pageSize: 50, totalCount: items.length, items,
  categories: [{ id: 'c-paint', name: 'Paints' }, { id: 'c-putty', name: 'Putty' }],
  brands: [{ id: 'b-syn', name: 'Synthetic Colours' }],
  hasItemsWithoutBrand: true,
} });
const EMU = { productVariantId: 'v1', productName: 'Synthetic emulsion 20L', sku: 'EMU-20L', categoryName: 'Paints', brandName: 'Synthetic Colours', quantityHere: 4, companyQuantity: 4 };
const PUT = { productVariantId: 'v3', productName: 'Wall putty 40kg', sku: 'PUT-40', categoryName: 'Putty', brandName: null, quantityHere: 10, companyQuantity: 10 };

let root: Root; let box: HTMLDivElement;
const tick = async () => { await act(async () => { await new Promise((r) => setTimeout(r, 0)); }); };
const q = (id: string) => box.querySelector(`[data-testid="${id}"]`) as HTMLSelectElement;
const pick = async (id: string, value: string) => {
  const sel = q(id);
  await act(async () => {
    Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, 'value')!.set!.call(sel, value);
    sel.dispatchEvent(new Event('change', { bubbles: true }));
  });
  await tick();
};
const lastParams = () => stockAt.mock.calls[stockAt.mock.calls.length - 1][2];

beforeEach(async () => {
  stockAt.mockReset();
  stockAt.mockResolvedValue(answer([EMU, PUT]));
  box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box);
  await act(async () => { root.render(<StockByPlacePage />); });
  await tick(); await tick();
});
afterEach(() => { act(() => root.unmount()); box.remove(); });

describe('Stock by place filters (ENH-31b)', () => {
  it('shows category and brand columns and the filter lists from the server', () => {
    expect(Array.from(q('place-filter-category').options).map((o) => o.textContent)).toEqual(['All categories', 'Paints', 'Putty']);
    expect(Array.from(q('place-filter-brand').options).map((o) => o.textContent)).toEqual(['All brands', 'Synthetic Colours', 'No brand']);
    expect(q('place-row-EMU-20L').textContent).toContain('Paints');
    expect(q('place-row-EMU-20L').textContent).toContain('Synthetic Colours');
    expect(q('place-row-PUT-40').textContent).toContain('No brand');
  });

  it('asks the server with the category, the brand, or no brand, from page 1', async () => {
    stockAt.mockResolvedValue(answer([EMU]));
    await pick('place-filter-category', 'c-paint');
    expect(lastParams()).toMatchObject({ categoryId: 'c-paint', page: 1 });
    expect(lastParams().brandId).toBeUndefined();

    await pick('place-filter-brand', 'b-syn');
    expect(lastParams()).toMatchObject({ categoryId: 'c-paint', brandId: 'b-syn', page: 1 });

    stockAt.mockResolvedValue(answer([PUT]));
    await pick('place-filter-category', '');
    await pick('place-filter-brand', '__none__');
    expect(lastParams()).toMatchObject({ noBrand: true, page: 1 });
    expect(lastParams().brandId).toBeUndefined();
    expect(lastParams().categoryId).toBeUndefined();
    expect(box.querySelector('[data-testid="place-row-PUT-40"]')).not.toBeNull();

    stockAt.mockResolvedValue(answer([EMU, PUT]));
    const clear = Array.from(box.querySelectorAll('button')).find((b) => b.textContent === 'Clear filters')!;
    await act(async () => { clear.click(); });
    await tick();
    expect(lastParams().noBrand).toBeUndefined();
    expect(lastParams().categoryId).toBeUndefined();
  });
});
