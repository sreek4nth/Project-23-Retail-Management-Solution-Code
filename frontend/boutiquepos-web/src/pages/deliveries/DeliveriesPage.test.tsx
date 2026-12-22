// W4 slice 6 (NR-03, NR-14; W4-01, W4-04): arrange a delivery of a Shop 1 bill from Shop 2, stop a quantity above
// what is left, show the delivery list without prices, and let the supplying shop record a failed attempt (needs a
// reason) or mark it delivered. Synthetic data.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import DeliveriesPage from './DeliveriesPage';
import type { DeliveryTask } from '../../types/deliveries';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const list = vi.fn(), bill = vi.fn(), places = vi.fn(), create = vi.fn(), step = vi.fn();
vi.mock('../../services/deliveries/deliveriesService', () => ({
  deliveriesService: {
    list: (...a: unknown[]) => list(...a), bill: (...a: unknown[]) => bill(...a), places: (...a: unknown[]) => places(...a),
    create: (...a: unknown[]) => create(...a), step: (...a: unknown[]) => step(...a),
  },
}));

const task = (over: Partial<DeliveryTask> = {}): DeliveryTask => ({
  deliveryTaskId: 't1', taskNumber: 'DLV/26-27/000001', invoiceNumber: 'SYN/C1/1', issuingShop: 'C1 · Billing shop', issuingLegalEntity: 'Synthetic Paints A',
  issuingShopId: 's1', supplyingShop: 'C2 · Delivery shop', supplyingPlace: 'Shop C2 · Delivery shop', supplyingShopId: 's2', state: 'Pending',
  customerName: 'Synthetic customer', customerMobile: '9000000001', deliveryAddress: 'Synthetic site', note: null, failedAttempts: 0, lastFailureReason: null,
  createdAt: '2026-12-22T06:00:00Z', deliveredAt: null, receivedBy: null, cancelReason: null, canDeliver: true, canCancel: false,
  lines: [{ saleItemId: 'i1', productName: 'Synthetic emulsion 20 L', sku: 'SYN-EM20', quantity: 4, unitCode: null }], events: [],
  ...over,
});

let root: Root;
let box: HTMLDivElement;
beforeEach(() => {
  [list, bill, places, create, step].forEach(f => f.mockReset());
  box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box);
});
afterEach(() => { act(() => root.unmount()); box.remove(); });

const setValue = (el: HTMLInputElement, v: string) => {
  Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(el, v);
  el.dispatchEvent(new Event('input', { bubbles: true }));
};
const button = (text: string) => Array.from(box.querySelectorAll('button')).find(b => b.textContent === text)!;
const byLabel = (label: string) => box.querySelector(`[aria-label="${label}"]`) as HTMLInputElement;

describe('DeliveriesPage (W4 slice 6)', () => {
  it('finds the bill, offers only the other shops, stops too much and sends the delivery', async () => {
    list.mockResolvedValue([]);
    bill.mockResolvedValue({ saleId: 'sale1', invoiceNumber: 'SYN/C1/1', issuingShopId: 's1', customerName: 'Synthetic customer', customerMobile: '9000000001',
      lines: [{ saleItemId: 'i1', productName: 'Synthetic emulsion 20 L', sku: 'SYN-EM20', sold: 4, onDeliveries: 1, returned: 0, remaining: 3 }] });
    places.mockResolvedValue([{ kind: 'Shop', locationId: 's2', shopId: 's2', label: 'Shop C2 · Delivery shop' }]);
    create.mockResolvedValue(task());
    await act(async () => { root.render(<DeliveriesPage />); });

    await act(async () => { setValue(byLabel('Bill number'), 'SYN/C1/1'); });
    await act(async () => { button('Find bill').click(); });
    expect(bill).toHaveBeenCalledWith('SYN/C1/1');
    expect(byLabel('Deliver Synthetic emulsion 20 L').value).toBe('3');

    await act(async () => { setValue(byLabel('Deliver Synthetic emulsion 20 L'), '4'); });
    await act(async () => { button('Create delivery').click(); });
    expect(create).not.toHaveBeenCalled();
    expect(box.querySelector('[role="alert"]')!.textContent).toContain('only 3');

    await act(async () => { setValue(byLabel('Deliver Synthetic emulsion 20 L'), '3'); setValue(byLabel('Delivery address'), 'Synthetic site'); });
    await act(async () => { button('Create delivery').click(); });
    expect(create).toHaveBeenCalledWith({ saleId: 'sale1', supplyingKind: 'Shop', supplyingLocationId: 's2',
      lines: [{ saleItemId: 'i1', quantity: 3 }], deliveryAddress: 'Synthetic site', note: undefined });
  });

  it('shows the list without prices; a failed attempt needs a reason; delivered is sent', async () => {
    list.mockResolvedValue([task()]);
    step.mockResolvedValue(task({ state: 'Delivered' }));
    await act(async () => { root.render(<DeliveriesPage />); });

    const card = box.querySelector('[data-testid="delivery-DLV/26-27/000001"]')!;
    expect(card.textContent).toContain('Synthetic emulsion 20 L');
    expect(card.textContent).toContain('Goods from Shop C2');
    expect(card.textContent).not.toContain('₹');
    expect(box.textContent).not.toContain('Cancel delivery');

    await act(async () => { button('Could not deliver').click(); });
    await act(async () => { button('Save').click(); });
    expect(step).not.toHaveBeenCalled();
    await act(async () => { setValue(byLabel('Reason'), 'Customer not at site'); });
    await act(async () => { button('Save').click(); });
    expect(step).toHaveBeenCalledWith('t1', 'failed', 'Customer not at site');

    step.mockClear();
    await act(async () => { button('Mark delivered').click(); });
    await act(async () => { setValue(byLabel('Received by'), 'Site supervisor'); });
    await act(async () => { button('Save').click(); });
    expect(step).toHaveBeenCalledWith('t1', 'delivered', 'Site supervisor');
  });
});
