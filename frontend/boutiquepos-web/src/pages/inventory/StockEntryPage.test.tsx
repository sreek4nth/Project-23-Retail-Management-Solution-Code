import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { productSearchService } from '../../services/billing/productSearchService';
import { variantService } from '../../services/catalog/variantService';
import StockEntryPage from './StockEntryPage';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../../services/billing/productSearchService', () => ({ productSearchService: { search: vi.fn() } }));
vi.mock('../../services/catalog/variantService', () => ({ variantService: { getById: vi.fn() } }));
vi.mock('../../services/supplier/supplierService', () => ({ supplierService: { getAll: () => Promise.resolve([]) } }));

const item = { productVariantId: 'v1', productId: 'p1', productName: 'Primer', sku: 'PR-1L', size: '1L', color: 'White' };

let root: Root;
let box: HTMLDivElement;
const button = (text: string) => Array.from(box.querySelectorAll('button')).find((b) => b.textContent === text)!;
const cost = () => box.querySelector<HTMLInputElement>('input[name=costPrice]')!.value;

const typeSearch = async (text: string) => {
  const input = box.querySelector<HTMLInputElement>('input[type=search]')!;
  const setValue = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!;
  await act(async () => {
    setValue.call(input, text);
    input.dispatchEvent(new Event('input', { bubbles: true }));
  });
  await act(async () => { await vi.advanceTimersByTimeAsync(300); });
};

beforeEach(async () => {
  vi.useFakeTimers();
  vi.mocked(productSearchService.search).mockReset().mockResolvedValue({ data: [item] } as never);
  vi.mocked(variantService.getById).mockReset().mockResolvedValue({ data: { costPrice: 75 } } as never);
  box = document.createElement('div');
  document.body.appendChild(box);
  root = createRoot(box);
  await act(async () => root.render(<MemoryRouter><StockEntryPage /></MemoryRouter>));
});

afterEach(() => {
  act(() => root.unmount());
  box.remove();
  vi.useRealTimers();
});

describe('StockEntryPage item search', () => {
  it('searches only after 2 letters', async () => {
    await typeSearch('P');
    expect(productSearchService.search).not.toHaveBeenCalled();
    await typeSearch('PR');
    expect(productSearchService.search).toHaveBeenCalledWith('PR');
  });

  it('fills the last cost price of the chosen item', async () => {
    await typeSearch('PR');
    await act(async () => button('Primer — PR-1L (1L, White)').click());
    expect(variantService.getById).toHaveBeenCalledWith('p1', 'v1');
    expect(cost()).toBe('75');
  });

  it('leaves the cost at 0 and tells the user when it cannot be loaded', async () => {
    vi.mocked(variantService.getById).mockRejectedValue(new Error('offline'));
    await typeSearch('PR');
    await act(async () => button('Primer — PR-1L (1L, White)').click());
    expect(cost()).toBe('0');
    expect(box.textContent).toContain('The last cost price could not be loaded. Please enter it.');
  });

  it('lets the user choose another item', async () => {
    await typeSearch('PR');
    await act(async () => button('Primer — PR-1L (1L, White)').click());
    await act(async () => button('Change').click());
    expect(box.querySelector('input[type=search]')).not.toBeNull();
  });
});