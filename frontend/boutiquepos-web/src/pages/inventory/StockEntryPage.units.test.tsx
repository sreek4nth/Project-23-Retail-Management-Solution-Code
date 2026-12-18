import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { productSearchService } from '../../services/billing/productSearchService';
import { variantUnitService } from '../../services/catalog/variantUnitService';
import { stockEntryService } from '../../services/inventory/stockEntryService';
import StockEntryPage from './StockEntryPage';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../../services/billing/productSearchService', () => ({ productSearchService: { search: vi.fn() } }));
vi.mock('../../services/catalog/variantService', () => ({ variantService: { getById: () => Promise.resolve({ data: { costPrice: 8.5 } }) } }));
vi.mock('../../services/catalog/variantUnitService', () => ({ variantUnitService: { getAll: vi.fn() } }));
vi.mock('../../services/inventory/stockEntryService', () => ({ stockEntryService: { addStockEntry: vi.fn() } }));
vi.mock('../../services/supplier/supplierService', () => ({ supplierService: { getAll: () => Promise.resolve([]) } }));

const item = { productVariantId: 'v1', productId: 'p1', productName: 'Primer', sku: 'PR-1L', size: null, color: null };
const units = [
  { id: 'r1', unitId: 'u-pcs', code: 'PCS', name: 'Pieces', decimalPlaces: 0, factor: 1, isBase: true },
  { id: 'r2', unitId: 'u-box', code: 'BOX', name: 'Box', decimalPlaces: 1, factor: 12, isBase: false },
];

let root: Root;
let box: HTMLDivElement;
const button = (text: string) => Array.from(box.querySelectorAll('button')).find((b) => b.textContent === text)!;
const setInput = async (el: HTMLInputElement | HTMLSelectElement, value: string) => {
  const proto = el instanceof HTMLSelectElement ? HTMLSelectElement.prototype : HTMLInputElement.prototype;
  await act(async () => {
    Object.getOwnPropertyDescriptor(proto, 'value')!.set!.call(el, value);
    el.dispatchEvent(new Event(el instanceof HTMLSelectElement ? 'change' : 'input', { bubbles: true }));
  });
};

beforeEach(async () => {
  vi.useFakeTimers();
  vi.mocked(productSearchService.search).mockReset().mockResolvedValue({ data: [item] } as never);
  vi.mocked(variantUnitService.getAll).mockReset().mockResolvedValue({ data: units } as never);
  vi.mocked(stockEntryService.addStockEntry).mockReset().mockResolvedValue({ updatedQuantityOnHand: 30 } as never);
  box = document.createElement('div');
  document.body.appendChild(box);
  root = createRoot(box);
  await act(async () => root.render(<MemoryRouter><StockEntryPage /></MemoryRouter>));
  await setInput(box.querySelector('input[type=search]')!, 'PR');
  await act(async () => { await vi.advanceTimersByTimeAsync(300); });
  await act(async () => button('Primer — PR-1L').click());
});

afterEach(() => {
  act(() => root.unmount());
  box.remove();
  vi.useRealTimers();
});

describe('StockEntryPage units', () => {
  it('sends a quantity in boxes as enteredQuantity with the unit', async () => {
    await setInput(box.querySelector('select[aria-label="Unit"]')!, 'u-box');
    await setInput(box.querySelector('input[name=quantity]')!, '2.5');
    expect(box.textContent).toContain('= 30 PCS');
    await act(async () => box.querySelector('form')!.requestSubmit());
    expect(stockEntryService.addStockEntry).toHaveBeenCalledWith(
      expect.objectContaining({ productVariantId: 'v1', unitId: 'u-box', enteredQuantity: 2.5, quantity: 0, costPrice: 8.5 }));
  });

  it('sends the base quantity as before when the base unit is used', async () => {
    await setInput(box.querySelector('input[name=quantity]')!, '5');
    await act(async () => box.querySelector('form')!.requestSubmit());
    const sent = vi.mocked(stockEntryService.addStockEntry).mock.calls[0][0];
    expect(sent.quantity).toBe(5);
    expect(sent.unitId).toBeUndefined();
  });
});
