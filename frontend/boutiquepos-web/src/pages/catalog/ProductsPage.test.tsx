import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { productService } from '../../services/catalog/productService';
import ProductsPage from './ProductsPage';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../../services/catalog/productService', () => ({ productService: { getPage: vi.fn(), update: vi.fn() } }));
vi.mock('../../services/catalog/categoryService', () => ({
  categoryService: { getAll: () => Promise.resolve({ data: [{ id: 'c1', name: 'Paints' }] }) },
}));
vi.mock('../../services/catalog/brandService', () => ({ brandService: { getAll: () => Promise.resolve({ data: [] }) } }));

const product = {
  id: 'p1', name: 'Primer', productCode: 'PR1', categoryId: 'c1', categoryName: 'Paints',
  gstRate: 18, isTaxInclusive: true, isActive: true, variantCount: 1, createdAt: '',
};

let root: Root;
let box: HTMLDivElement;
const button = (text: string) => Array.from(box.querySelectorAll('button')).find((b) => b.textContent?.trim() === text)!;

beforeEach(async () => {
  vi.mocked(productService.update).mockReset().mockResolvedValue({} as never);
  vi.mocked(productService.getPage).mockReset()
    .mockImplementation(({ page }) => Promise.resolve({ data: { items: [product], totalCount: 30, page, totalPages: 2 } }) as never);
  box = document.createElement('div');
  document.body.appendChild(box);
  root = createRoot(box);
  await act(async () => root.render(<MemoryRouter><ProductsPage /></MemoryRouter>));
});

afterEach(() => {
  act(() => root.unmount());
  box.remove();
});

describe('ProductsPage', () => {
  it('loads the first page, then the next page', async () => {
    expect(box.textContent).toContain('Page 1 of 2 (30 in total)');
    expect(button('Previous').disabled).toBe(true);
    await act(async () => button('Next').click());
    expect(productService.getPage).toHaveBeenLastCalledWith(expect.objectContaining({ page: 2 }));
    expect(button('Next').disabled).toBe(true);
  });

  it('a quick Next click is not undone by the search timer (W2 slice 1)', async () => {
    await act(async () => button('Next').click());
    await act(async () => { await new Promise((r) => setTimeout(r, 400)); });
    expect(productService.getPage).toHaveBeenLastCalledWith(expect.objectContaining({ page: 2 }));
    expect(box.textContent).toContain('Page 2 of 2');
  });

  it('keeps "price includes GST" when a product is edited', async () => {
    await act(async () => button('Edit').click());
    await act(async () => box.querySelector('form')!.requestSubmit());
    expect(productService.update).toHaveBeenCalledWith('p1', expect.objectContaining({ isTaxInclusive: true }));
  });
});