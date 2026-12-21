// W2 slice 8a (NR-14): stock at the main place first, with the whole-business quantity.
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
        { kind: 'Shop', locationId: 's2', shopId: 's2', code: 'S2', name: 'Town shop', label: 'S2 – Town shop', isDefault: false },
        { kind: 'Shop', locationId: 's1', shopId: 's1', code: 'S1', name: 'Main shop', label: 'S1 – Main shop', isDefault: true },
      ] }),
      stockAt: (...a: unknown[]) => stockAt(...a),
    },
  };
});

let root: Root;
let box: HTMLDivElement;
beforeEach(() => {
  stockAt.mockReset();
  stockAt.mockResolvedValue({ data: {
    place: {}, page: 1, pageSize: 50, totalCount: 2,
    items: [
      { productVariantId: 'v1', productName: 'Wall putty', sku: 'PUT-1KG', quantityHere: 11, companyQuantity: 14 },
      { productVariantId: 'v2', productName: 'Brush', sku: 'BRUSH-4', quantityHere: -1, companyQuantity: 5 },
    ] } });
  box = document.createElement('div');
  root = createRoot(box);
});
afterEach(() => act(() => root.unmount()));

describe('StockByPlacePage (W2 slice 8a)', () => {
  it('opens at the main place and shows here / whole business, with a note for stock below zero', async () => {
    await act(async () => { root.render(<StockByPlacePage />); });
    expect(stockAt).toHaveBeenCalledWith('Shop', 's1', { search: undefined, page: 1, pageSize: 50 });
    const putty = box.querySelector('[data-testid="place-row-PUT-1KG"]')!.textContent;
    expect(putty).toContain('11');
    expect(putty).toContain('14');
    expect(box.textContent).toContain('more was sold here than was moved here');
  });
});
