// W2 slice 10 (UX-03; check W2-05): a product can be found and added by keyboard only:
// type the name, Down / Up to move, Enter to add. Out-of-stock items are not added.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import ProductSearchPanel from './ProductSearchPanel';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const results = [
  { productVariantId: 'v1', productId: 'p1', productName: 'Wall putty', sku: 'PUT-1KG', sellingPrice: 600, quantityAvailable: 5, categoryName: 'Putty' },
  { productVariantId: 'v2', productId: 'p2', productName: 'Wall primer', sku: 'PRM-1L', sellingPrice: 300, quantityAvailable: 0, categoryName: 'Paints' },
  { productVariantId: 'v3', productId: 'p3', productName: 'Wall brush', sku: 'BRUSH-4', sellingPrice: 250, quantityAvailable: 3, categoryName: 'Tools' },
];
vi.mock('../../services/billing/productSearchService', () => ({
  productSearchService: { search: () => Promise.resolve({ data: results }) },
}));

let root: Root;
let box: HTMLDivElement;
beforeEach(() => { box = document.createElement('div'); root = createRoot(box); });
afterEach(() => act(() => root.unmount()));

const key = (k: string) => box.querySelector('input')!.dispatchEvent(new KeyboardEvent('keydown', { key: k, bubbles: true }));

describe('ProductSearchPanel keyboard (W2 slice 10)', () => {
  it('Down / Up move the highlight and Enter adds the highlighted item, skipping out-of-stock', async () => {
    const onSelect = vi.fn();
    await act(async () => { root.render(<ProductSearchPanel onSelect={onSelect} />); });
    await act(async () => { await new Promise((r) => setTimeout(r, 350)); });

    expect(box.querySelector('[data-testid="product-result-PUT-1KG"]')!.getAttribute('aria-selected')).toBe('true');
    await act(async () => { key('Enter'); });
    expect(onSelect).toHaveBeenLastCalledWith(results[0]);

    await act(async () => { key('ArrowDown'); });
    expect(box.querySelector('[data-testid="product-result-PRM-1L"]')!.getAttribute('aria-selected')).toBe('true');
    await act(async () => { key('Enter'); });
    expect(onSelect).toHaveBeenCalledTimes(1);   // out of stock: not added

    await act(async () => { key('ArrowDown'); key('ArrowDown'); });   // stops at the last result
    await act(async () => { key('Enter'); });
    expect(onSelect).toHaveBeenLastCalledWith(results[2]);
    await act(async () => { key('ArrowUp'); key('ArrowUp'); key('ArrowUp'); });
    expect(box.querySelector('[data-testid="product-result-PUT-1KG"]')!.getAttribute('aria-selected')).toBe('true');
  });
});
