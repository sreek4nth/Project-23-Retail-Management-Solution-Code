import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import BillingCartPanel from './BillingCartPanel';
import { quantityLabel } from '../../services/billing/quantityLabel';
import type { CartItem } from '../../types/billing';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

// W2 slice 4a (GAP-W1-026): a cart line sold in tins. Emulsion is kept in LTR; TIN = 20 LTR.
const units = [
  { id: 'u1', unitId: 'ltr', code: 'LTR', name: 'Litre', decimalPlaces: 2, factor: 1, isBase: true },
  { id: 'u2', unitId: 'tin', code: 'TIN', name: 'Tin', decimalPlaces: 0, factor: 20, isBase: false },
];
vi.mock('../../services/catalog/variantUnitService', () => ({
  variantUnitService: { getAll: () => Promise.resolve({ data: units }) },
}));

const tinLine: CartItem = {
  productVariantId: 'v1', productId: 'p1', productName: 'Interior emulsion', sku: 'EMU-WHT', sellingPrice: 120, gstRate: 18,
  quantityAvailable: 100, quantity: 40, isTaxInclusive: true,
  unitId: 'tin', unitCode: 'TIN', unitFactor: 20, enteredQuantity: 2,
};

let root: Root;
let box: HTMLDivElement;
beforeEach(() => { box = document.createElement('div'); root = createRoot(box); });
afterEach(() => act(() => root.unmount()));

const show = (item: CartItem, onUpdateUnit = vi.fn(), onUpdateQuantity = vi.fn()) =>
  act(async () => root.render(
    <BillingCartPanel items={[item]} onUpdateQuantity={onUpdateQuantity} onRemove={() => {}}
      onUpdateLineDiscount={() => {}} onUpdateUnit={onUpdateUnit} />,
  ));

function setValue(el: HTMLInputElement, value: string) {
  Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(el, value);
  el.dispatchEvent(new Event('input', { bubbles: true }));
}

describe('BillingCartPanel units (W2 slice 4a)', () => {
  it('shows the unit choice, the price per tin and the quantity in tins', async () => {
    await show(tinLine);
    const select = box.querySelector<HTMLSelectElement>('select[aria-label="Unit"]')!;
    expect(Array.from(select.options).map((o) => o.text)).toEqual(['LTR (base unit)', 'TIN (1 = 20 LTR)']);
    expect(select.value).toBe('tin');
    expect(box.querySelector('[data-testid="unit-price-v1"]')!.textContent).toContain('₹2400.00 per TIN');
    expect(box.querySelector<HTMLInputElement>('input[aria-label="Quantity"]')!.value).toBe('2');
  });

  it('typing 3 tins sends 3 tins (the page makes it 60 LTR); never more tins than in stock', async () => {
    const onUpdateUnit = vi.fn();
    const onUpdateQuantity = vi.fn();
    await show(tinLine, onUpdateUnit, onUpdateQuantity);
    const qty = box.querySelector<HTMLInputElement>('input[aria-label="Quantity"]')!;
    await act(async () => setValue(qty, '3'));
    expect(onUpdateUnit).toHaveBeenLastCalledWith('v1', expect.objectContaining({ unitId: 'tin', factor: 20 }), 3);
    await act(async () => setValue(qty, '9'));
    expect(onUpdateUnit).toHaveBeenLastCalledWith('v1', expect.objectContaining({ unitId: 'tin' }), 5); // 100 LTR = 5 TIN
    expect(onUpdateQuantity).not.toHaveBeenCalled();
  });

  it('prints "2 TIN (40)" for a line sold in tins and the plain quantity otherwise', () => {
    expect(quantityLabel({ quantity: 40, enteredUnitCode: 'TIN', enteredQuantity: 2 })).toBe('2 TIN (40)');
    expect(quantityLabel({ quantity: 3 })).toBe('3');
  });
});
