import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import BillingCartPanel from './BillingCartPanel';
import type { CartItem } from '../../types/billing';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

// P2b: the counter shows the bill lines as a compact table; the same rules as the card layout.
const units = [
  { id: 'u1', unitId: 'ltr', code: 'LTR', name: 'Litre', decimalPlaces: 2, factor: 1, isBase: true },
  { id: 'u2', unitId: 'tin', code: 'TIN', name: 'Tin', decimalPlaces: 0, factor: 20, isBase: false },
];
vi.mock('../../services/catalog/variantUnitService', () => ({
  variantUnitService: { getAll: () => Promise.resolve({ data: units }) },
}));

const line = (over: Partial<CartItem> = {}): CartItem => ({
  productVariantId: 'v1', productId: 'p1', productName: 'Interior emulsion', sku: 'EMU-WHT', sellingPrice: 100, gstRate: 18,
  quantityAvailable: 10, quantity: 2, isTaxInclusive: true, ...over,
});

let root: Root;
let box: HTMLDivElement;
beforeEach(() => { box = document.createElement('div'); root = createRoot(box); });
afterEach(() => act(() => root.unmount()));

function setValue(el: HTMLInputElement, value: string) {
  Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(el, value);
  el.dispatchEvent(new Event('input', { bubbles: true }));
}

describe('BillingCartPanel table layout (P2b)', () => {
  it('one row per line with number, quantity and amount after discount; quantity stays within stock', async () => {
    const onQty = vi.fn();
    const onRemove = vi.fn();
    await act(async () => root.render(
      <BillingCartPanel layout="table" items={[line({ lineDiscountType: 'Fixed', lineDiscountValue: 20 }), line({ productVariantId: 'v2', sku: 'PRI-001', productName: 'Primer' })]}
        onUpdateQuantity={onQty} onRemove={onRemove} onUpdateLineDiscount={() => {}} />,
    ));
    const rows = box.querySelectorAll('tbody tr[data-testid^="cart-line-"]');
    expect(rows.length).toBe(2);
    const first = rows[0] as HTMLTableRowElement;
    expect(first.cells[0].textContent).toBe('1');
    expect(first.textContent).toContain('180.00'); // 2 × 100 − 20
    expect(first.textContent).toContain('−20.00');
    const qty = first.querySelector('input[aria-label="Quantity"]') as HTMLInputElement;
    await act(async () => setValue(qty, '50'));
    expect(onQty).toHaveBeenCalledWith('v1', 10);
    await act(async () => (rows[1].querySelector('button[aria-label="Remove"]') as HTMLButtonElement).click());
    expect(onRemove).toHaveBeenCalledWith('v2');
    expect(box.textContent).not.toContain('Subtotal (before discounts)'); // P5d: shown in the counter's bill summary
  });

  it('a changed price shows the approval note under the line and can be put back', async () => {
    const onPrice = vi.fn();
    await act(async () => root.render(
      <BillingCartPanel layout="table" items={[line({ overrideUnitPrice: 90 })]}
        onUpdateQuantity={() => {}} onRemove={() => {}} onUpdateLineDiscount={() => {}} onUpdatePrice={onPrice} />,
    ));
    expect(box.textContent).toContain('Price change needs manager approval (list ₹100.00)');
    const back = Array.from(box.querySelectorAll('button')).find((b) => b.textContent === 'Use catalogue price')!;
    await act(async () => back.click());
    expect(onPrice).toHaveBeenCalledWith('v1', undefined);
  });

  it('an estimate line is fixed: no quantity change, no price box, and the note says so', async () => {
    await act(async () => root.render(
      <BillingCartPanel layout="table" items={[line({ estimateLineId: 'e1', estimateNumber: 'EST-7' })]}
        onUpdateQuantity={() => {}} onRemove={() => {}} onUpdateLineDiscount={() => {}} onUpdatePrice={() => {}} onUpdateUnit={() => {}} />,
    ));
    expect((box.querySelector('input[aria-label="Quantity"]') as HTMLInputElement).disabled).toBe(true);
    expect(box.querySelector('#price-v1')).toBeNull();
    expect(box.querySelector('select[aria-label="Unit"]')).toBeNull();
    expect(box.textContent).toContain('From estimate EST-7');
  });

  it('the empty bill says how to add an item', async () => {
    await act(async () => root.render(
      <BillingCartPanel layout="table" items={[]} onUpdateQuantity={() => {}} onRemove={() => {}} onUpdateLineDiscount={() => {}} />,
    ));
    expect(box.textContent).toContain('No items added yet. Scan a barcode or press F2');
  });
});
