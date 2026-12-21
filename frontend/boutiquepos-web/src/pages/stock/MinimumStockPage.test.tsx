// W2 slice 8c (NR-15): minimum stock per place and the reorder list.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import MinimumStockPage from './MinimumStockPage';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const minimums = vi.fn();
const setMinimum = vi.fn();
vi.mock('../../services/stock/stockPlacesService', async (importOriginal) => {
  const real = await importOriginal<typeof import('../../services/stock/stockPlacesService')>();
  return {
    ...real,
    stockPlacesService: {
      places: () => Promise.resolve({ data: [{ kind: 'Shop', locationId: 's1', shopId: 's1', code: 'S1', name: 'Main shop', label: 'S1 – Main shop', isDefault: true }] }),
      minimums: (...a: unknown[]) => minimums(...a),
      setMinimum: (...a: unknown[]) => setMinimum(...a),
    },
  };
});
vi.mock('../../components/billing/ProductSearchPanel', () => ({
  default: ({ onSelect }: { onSelect: (i: unknown) => void }) => (
    <button type="button" onClick={() => onSelect({ productVariantId: 'v1', productName: 'Wall putty', sku: 'PUT-1KG' })}>pick putty</button>
  ),
}));

let root: Root;
let box: HTMLDivElement;
beforeEach(() => {
  minimums.mockReset(); setMinimum.mockReset();
  minimums.mockResolvedValue({ data: [{ productVariantId: 'v1', productName: 'Wall putty', sku: 'PUT-1KG', minimumQuantity: 5, quantityHere: 3, shortBy: 2 }] });
  setMinimum.mockResolvedValue({ data: true });
  box = document.createElement('div');
  root = createRoot(box);
});
afterEach(() => act(() => root.unmount()));

describe('MinimumStockPage (W2 slice 8c)', () => {
  it('shows short-by and saves a new minimum for the place', async () => {
    await act(async () => { root.render(<MinimumStockPage />); });
    expect(minimums).toHaveBeenCalledWith('Shop', 's1', false);
    expect(box.querySelector('[data-testid="min-PUT-1KG"]')!.textContent).toContain('2');
    await act(async () => { Array.from(box.querySelectorAll('button')).find((b) => b.textContent === 'pick putty')!.click(); });
    const input = box.querySelector<HTMLInputElement>('[aria-label="New minimum"]')!;
    await act(async () => {
      Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(input, '8');
      input.dispatchEvent(new Event('input', { bubbles: true }));
    });
    await act(async () => { Array.from(box.querySelectorAll('button')).find((b) => b.textContent === 'Save minimum')!.click(); });
    expect(setMinimum).toHaveBeenCalledWith('Shop', 's1', 'v1', 8);
    expect(box.textContent).toContain('Minimum saved.');
  });
});
