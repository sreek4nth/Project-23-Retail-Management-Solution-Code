// W4 slice 7 (NR-10, CTL-07, CTL-09, OPS-08; W4-06): the return screen offers the delivery and the place the goods
// go back to; the over-limit credit approval sends the approver and this sale's credit amount; the exception list
// shows each problem with a link. Synthetic data.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import ReturnDeliveryChooser, { type ReturnDeliveryChoice } from './ReturnDeliveryChooser';
import CreditOverLimitApproval from '../billing/CreditOverLimitApproval';
import ExceptionListPage from '../../pages/exceptions/ExceptionListPage';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const list = vi.fn(), places = vi.fn(), approveOverLimit = vi.fn(), get = vi.fn();
vi.mock('../../services/deliveries/deliveriesService', () => ({
  deliveriesService: { list: (...a: unknown[]) => list(...a), places: (...a: unknown[]) => places(...a) },
}));
vi.mock('../../services/customer/creditLimitService', () => ({
  creditLimitService: { approveOverLimit: (...a: unknown[]) => approveOverLimit(...a) },
}));
vi.mock('../../api/apiClient', () => ({ default: { get: (...a: unknown[]) => get(...a) } }));
vi.mock('../../shop/ShopContext', () => ({ useShop: () => ({ scope: { allShops: true, shops: [] }, currentShop: null }) }));

let root: Root;
let box: HTMLDivElement;
beforeEach(() => {
  [list, places, approveOverLimit, get].forEach(f => f.mockReset());
  box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box);
});
afterEach(() => { act(() => root.unmount()); box.remove(); });

const setValue = (el: HTMLInputElement | HTMLSelectElement, v: string) => {
  const proto = el instanceof HTMLSelectElement ? HTMLSelectElement.prototype : HTMLInputElement.prototype;
  Object.getOwnPropertyDescriptor(proto, 'value')!.set!.call(el, v);
  el.dispatchEvent(new Event(el instanceof HTMLSelectElement ? 'change' : 'input', { bubbles: true }));
};

describe('W4 slice 7 screens', () => {
  it('offers the delivered delivery and the place the goods go back to', async () => {
    list.mockResolvedValue([{ deliveryTaskId: 't1', taskNumber: 'DLV/1', supplyingPlace: 'Shop S2 · Delivery shop' }]);
    places.mockResolvedValue([{ kind: 'Shop', locationId: 's2', shopId: 's2', label: 'Shop S2 · Delivery shop' }]);
    let choice: ReturnDeliveryChoice = {};
    const render = () => root.render(<ReturnDeliveryChooser saleId="sale1" value={choice} onChange={v => { choice = v; render(); }} />);
    await act(async () => { render(); });
    expect(list).toHaveBeenCalledWith('Delivered', 'sale1');

    await act(async () => { setValue(box.querySelector('select[aria-label="Delivery of this return"]') as HTMLSelectElement, 't1'); });
    await act(async () => { setValue(box.querySelector('select[aria-label="Goods go back to"]') as HTMLSelectElement, 'Shop:s2'); });
    expect(choice).toEqual({ deliveryTaskId: 't1', returnLocationKind: 'Shop', returnLocationId: 's2' });
  });

  it('shows nothing when the bill has no delivered delivery', async () => {
    list.mockResolvedValue([]);
    places.mockResolvedValue([]);
    await act(async () => { root.render(<ReturnDeliveryChooser saleId="sale1" value={{}} onChange={() => {}} />); });
    expect(box.querySelector('[data-testid="return-delivery"]')).toBeNull();
  });

  it('sends the approver and this sale\'s credit amount, and needs both email and PIN', async () => {
    approveOverLimit.mockResolvedValue({ approvalTokenId: 'tok1' });
    const approved = vi.fn();
    await act(async () => { root.render(<CreditOverLimitApproval customerId="c1" creditAmount={200} onApproved={approved} onCancel={() => {}} />); });
    await act(async () => { box.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })); });
    expect(approveOverLimit).not.toHaveBeenCalled();
    await act(async () => {
      setValue(box.querySelector('input[aria-label="Approver email"]') as HTMLInputElement, 'manager@demo.test');
      setValue(box.querySelector('input[aria-label="Approver PIN"]') as HTMLInputElement, '4826');
    });
    await act(async () => { box.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })); });
    expect(approveOverLimit).toHaveBeenCalledWith('c1', 200, 'manager@demo.test', '4826');
    expect(approved).toHaveBeenCalledWith('tok1');
  });

  it('lists each exception with a link', async () => {
    get.mockResolvedValue({ data: [
      { kind: 'Delivery not done', shop: 'S2 · Delivery shop', reference: 'DLV/2 · bill SYN/1', detail: '1 failed attempt(s): Site closed', amount: null, at: '2026-12-22T10:00:00Z', link: '/deliveries' },
      { kind: 'Customer over credit limit', shop: 'All shops', reference: 'Synthetic contractor', detail: 'Owes 1200.00, limit 1000.00', amount: 200, at: '2026-12-22T09:00:00Z', link: '/customers/c1' },
    ] });
    await act(async () => { root.render(<MemoryRouter><ExceptionListPage /></MemoryRouter>); });
    expect(box.querySelector('[data-testid="exception-counts"]')!.textContent).toContain('Delivery not done: 1');
    expect(box.textContent).toContain('Site closed');
    expect(Array.from(box.querySelectorAll('a')).map(a => a.getAttribute('href'))).toEqual(['/deliveries', '/customers/c1']);
  });
});
