// P2 (productization): the counter's key bar buttons run the same actions as the keys; the payment window shows
// To pay and the change to give large; the UPI box shows the amount to pay by UPI next to the shop's UPI ID.
import { describe, expect, it, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import ShortcutBar from './ShortcutBar';
import CounterTenderDialog from './CounterTenderDialog';
import PaymentCapturePanel from '../billing/PaymentCapturePanel';
import { DEFAULT_COUNTER_KEYS } from '../../services/billing/counterKeys';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
let root: Root;
let box: HTMLDivElement;
beforeEach(() => { box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box); });
afterEach(() => { act(() => root.unmount()); box.remove(); });
const q = (id: string) => box.querySelector(`[data-testid="${id}"]`) as HTMLElement;

describe('P2 counter', () => {
  it('every key is also a button; a key that cannot be used now is disabled', async () => {
    const run = vi.fn();
    await act(async () => root.render(<ShortcutBar keys={DEFAULT_COUNTER_KEYS} onRun={run} available={{ tender: true, complete: false }} />));
    await act(async () => q('counter-key-tender').click());
    expect(run).toHaveBeenCalledWith('tender');
    expect((q('counter-key-complete') as HTMLButtonElement).disabled).toBe(true);
    expect(q('counter-key-tender').textContent).toContain(DEFAULT_COUNTER_KEYS.tender);
  });

  it('the payment window shows To pay and the change to give', async () => {
    const splits = [{ id: 'c', paymentMode: 'Cash' as const, amount: 118, cashReceived: 200, cashApplied: 118, changeGiven: 82 }];
    await act(async () => root.render(
      <CounterTenderDialog payable={118} lines={1} quantity={1} splits={splits} onChange={() => {}} creditMode={false} creditBlocked={false}
        upiPayee={null} canComplete completing={false} completeKey="F9" onComplete={() => {}} onClose={() => {}} />));
    expect(q('counter-net-payable').textContent).toBe('₹118.00');
    expect(box.querySelector('.ui-pay-top .is-back')!.textContent).toContain('Change to give₹82.00');
    expect(q('counter-received').textContent).toBe('₹200.00');
  });

  it('shows the UPI amount beside the UPI ID and the QR picture', async () => {
    const splits = [{ id: 'u', paymentMode: 'UPI' as const, amount: 250, referenceNumber: 'R1', operator: 'D' }];
    await act(async () => root.render(
      <PaymentCapturePanel grandTotal={250} splits={splits} onChange={() => {}} upiPayee={{ vpa: 'shop@bank', name: 'Synthetic shop', qrDataUrl: 'data:image/png;base64,AA==' }} />));
    expect(q('upi-payee').textContent).toContain('₹250.00 by UPI');
    expect(q('upi-payee').textContent).toContain('shop@bank');
    expect(q('upi-qr-image').getAttribute('alt')).toBe('UPI QR for shop@bank');
  });
});
