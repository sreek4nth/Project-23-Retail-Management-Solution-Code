// W4 slice 2 (NR-16; W4-02): a receipt can pay chosen dues. Oldest first is the default; when dues are chosen,
// the amounts go to the server; paying more than is open on a due is stopped before sending. Synthetic data.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import CollectCustomerPaymentModal from './CollectCustomerPaymentModal';
import type { OpenDue } from '../../types/customer';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const recordCollection = vi.fn(), getOpenDues = vi.fn();
vi.mock('../../services/customer/customerService', () => ({
  customerService: {
    recordCollection: (...a: unknown[]) => recordCollection(...a),
    getOpenDues: (...a: unknown[]) => getOpenDues(...a),
  },
}));

const due = (id: string, reference: string, open: number, ageDays: number): OpenDue => ({
  customerLedgerId: id, kind: 'Sale', reference, postedAt: '2026-12-01T10:00:00Z', amount: open, open,
  shopId: 's1', legalEntityId: 'e1', entityName: 'Synthetic Paints A', ageDays,
});

let root: Root;
let box: HTMLDivElement;
beforeEach(() => {
  recordCollection.mockReset(); getOpenDues.mockReset();
  getOpenDues.mockResolvedValue({ data: [due('d-old', 'INV/26-27/0001', 500, 40), due('d-new', 'INV/26-27/0009', 300, 3)] });
  recordCollection.mockResolvedValue({ data: { collectionId: 'c1', appliedAmount: 300, unappliedAmount: 50 } });
  box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box);
});
afterEach(() => { act(() => root.unmount()); box.remove(); });

const setValue = (el: HTMLInputElement, v: string) => {
  const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!;
  setter.call(el, v);
  el.dispatchEvent(new Event('input', { bubbles: true }));
};
const render = () => act(async () => {
  root.render(<CollectCustomerPaymentModal customerId="cust1" customerName="Synthetic painter" onCollected={() => {}} onCancel={() => {}} />);
});
const radio = (text: string) => Array.from(box.querySelectorAll('label')).find(l => l.textContent?.includes(text))!.querySelector('input')!;
const submit = () => act(async () => {
  box.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
});

describe('CollectCustomerPaymentModal dues (W4 slice 2)', () => {
  it('lists the open dues and sends no allocation for oldest first', async () => {
    await render();
    expect(box.querySelector('[data-testid="open-dues"]')!.textContent).toContain('INV/26-27/0001');
    await act(async () => { setValue(box.querySelector('[data-testid="collection-amount-input"]') as HTMLInputElement, '350'); });
    await submit();
    expect(recordCollection).toHaveBeenCalledTimes(1);
    expect(recordCollection.mock.calls[0][0].allocations).toBeUndefined();
  });

  it('sends the chosen dues and stops an amount above what is open', async () => {
    await render();
    await act(async () => { setValue(box.querySelector('[data-testid="collection-amount-input"]') as HTMLInputElement, '350'); });
    await act(async () => { radio('Choose dues').click(); });
    await act(async () => { (box.querySelector('input[aria-label="Pay INV/26-27/0009"]') as HTMLInputElement).click(); });
    const amount = box.querySelector('input[aria-label="Amount for INV/26-27/0009"]') as HTMLInputElement;
    expect(amount.value).toBe('300.00');   // starts at what is open

    await act(async () => { setValue(amount, '400'); });
    await submit();
    expect(recordCollection).not.toHaveBeenCalled();
    expect(box.querySelector('[data-testid="collect-payment-error"]')!.textContent).toContain('more than the ₹300.00 still open');

    await act(async () => { setValue(amount, '300'); });
    await submit();
    expect(recordCollection).toHaveBeenCalledTimes(1);
    expect(recordCollection.mock.calls[0][0].allocations).toEqual([{ customerLedgerId: 'd-new', amount: 300 }]);
  });

  it('starts a ticked due at the money received when that is less than what is open (W4 slice 9a, F-02)', async () => {
    await render();
    await act(async () => { setValue(box.querySelector('[data-testid="collection-amount-input"]') as HTMLInputElement, '100'); });
    await act(async () => { radio('Choose dues').click(); });
    await act(async () => { (box.querySelector('input[aria-label="Pay INV/26-27/0009"]') as HTMLInputElement).click(); });
    expect((box.querySelector('input[aria-label="Amount for INV/26-27/0009"]') as HTMLInputElement).value).toBe('100.00');
    await submit();
    expect(recordCollection.mock.calls[0][0].allocations).toEqual([{ customerLedgerId: 'd-new', amount: 100 }]);
  });
});
