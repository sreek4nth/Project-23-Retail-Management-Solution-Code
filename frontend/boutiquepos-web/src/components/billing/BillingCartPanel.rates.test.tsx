import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import BillingCartPanel from './BillingCartPanel';
import type { CartItem } from '../../types/billing';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

// W1 slice 7c: the Rate list on a cart line.
const base: CartItem = {
  productVariantId: 'v1', productId: 'p1', productName: 'Primer', sku: 'PR1-1L', sellingPrice: 100, gstRate: 0,
  quantityAvailable: 10, quantity: 1, isTaxInclusive: false,
  rates: [{ slot: 2, price: 90 }, { slot: 4, price: 85 }],
};
const names = ['Rate 1', 'Wholesale', 'Rate 3', 'Dealer', 'Rate 5'];

let root: Root;
let box: HTMLDivElement;
beforeEach(() => {
  box = document.createElement('div');
  root = createRoot(box);
});
afterEach(() => act(() => root.unmount()));

const show = (item: CartItem, onUpdateRate?: (id: string, slot: number | undefined) => void) =>
  act(async () => root.render(
    <BillingCartPanel items={[item]} onUpdateQuantity={() => {}} onRemove={() => {}} onUpdateLineDiscount={() => {}}
      onUpdatePrice={() => {}} onUpdateRate={onUpdateRate} rateNames={names} />,
  ));

describe('BillingCartPanel rates', () => {
  it('lists the selling price and the item rates with their names', async () => {
    await show(base, () => {});
    const select = box.querySelector<HTMLSelectElement>('#rate-v1')!;
    expect(Array.from(select.options).map((o) => o.text)).toEqual(['Selling price ₹100.00', 'Wholesale ₹90.00', 'Dealer ₹85.00']);
  });

  it('tells which rate was chosen (undefined = selling price)', async () => {
    const onUpdateRate = vi.fn();
    await show(base, onUpdateRate);
    const select = box.querySelector<HTMLSelectElement>('#rate-v1')!;
    await act(async () => {
      select.value = '4';
      select.dispatchEvent(new Event('change', { bubbles: true }));
    });
    expect(onUpdateRate).toHaveBeenLastCalledWith('v1', 4);
    await act(async () => {
      select.value = '';
      select.dispatchEvent(new Event('change', { bubbles: true }));
    });
    expect(onUpdateRate).toHaveBeenLastCalledWith('v1', undefined);
  });

  it('shows the chosen rate price on the line', async () => {
    await show({ ...base, rateSlot: 2, rateUnitPrice: 90, rateName: 'Wholesale' }, () => {});
    expect(box.textContent).toContain('₹90.00 each (Wholesale)');
    expect(box.textContent).toContain('₹90.00'); // subtotal uses the rate
  });

  it('has no Rate list when the user may not choose rates or the item has none', async () => {
    await show(base, undefined);
    expect(box.querySelector('#rate-v1')).toBeNull();
    await show({ ...base, rates: [] }, () => {});
    expect(box.querySelector('#rate-v1')).toBeNull();
  });

  // W2 slice 6b (NR-09): a line from an estimate keeps its quantity, rate and price.
  it('locks quantity, rate and price on a line from an estimate', async () => {
    await show({ ...base, rateSlot: 2, rateUnitPrice: 90, rateName: 'Wholesale', estimateLineId: 'l1', estimateNumber: 'EST/26-27/0002' }, () => {});
    expect(box.querySelector('#rate-v1')).toBeNull();
    expect(box.querySelector('#price-v1')).toBeNull();
    expect(box.querySelector<HTMLInputElement>('input[aria-label="Quantity"]')!.disabled).toBe(true);
    expect(box.querySelector('[data-testid="estimate-note-v1"]')!.textContent).toContain('from estimate EST/26-27/0002');
  });
});
