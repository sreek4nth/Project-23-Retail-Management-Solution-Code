// W5 slice 0 (W4 review 5.4, GAP-W4-001): the owner sets a shop's static UPI QR picture; the counter shows it with
// the UPI ID, and not at all when it was set for another UPI ID. Showing it checks no payment.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import UpiQrPanel from './UpiQrPanel';
import PaymentCapturePanel from '../billing/PaymentCapturePanel';
import type { MyShop } from '../../types/organization';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const get = vi.fn();
const set = vi.fn();
const remove = vi.fn();
vi.mock('../../services/payments/upiQrService', async (orig) => ({
  ...(await orig<typeof import('../../services/payments/upiQrService')>()),
  upiQrService: { get: (...a: unknown[]) => get(...a), set: (...a: unknown[]) => set(...a), remove: (...a: unknown[]) => remove(...a) },
}));

let box: HTMLDivElement; let root: Root;
beforeEach(() => { box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box); get.mockReset(); set.mockReset(); remove.mockReset(); });
afterEach(() => { act(() => root.unmount()); box.remove(); });

const setValue = (el: HTMLInputElement, v: string) => {
  Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(el, v);
  el.dispatchEvent(new Event('input', { bubbles: true }));
};
const shops: MyShop[] = [{ shopId: 's1', legalEntityId: 'e1', legalEntityName: 'Synthetic Paints A', code: 'C1', name: 'Main shop', capabilities: [] }];
const PNG = 'data:image/png;base64,iVBORw0KGgo=';
const base = { shopId: 's1', currentVpa: 'syntheticshop@okbank', currentName: 'Synthetic Paints A', width: 0, height: 0 };
const button = (text: string) => Array.from(box.querySelectorAll('button')).find((b) => b.textContent === text) as HTMLButtonElement;
const flush = async () => { await act(async () => { await new Promise((r) => setTimeout(r, 0)); }); };
// W5.1-0c: jsdom reads the picture file (FileReader) asynchronously, and on a slow machine that takes more than one
// tick; wait until the expected result is there (at most 5 s) instead of assuming one tick is enough.
const until = async (ok: () => boolean) => {
  for (let i = 0; i < 250 && !ok(); i++) await act(async () => { await new Promise((r) => setTimeout(r, 20)); });
};

describe('UPI QR picture (W5 slice 0)', () => {
  it('needs a PNG/JPEG file and the UPI ID typed, sends both, and shows the saved picture', async () => {
    get.mockResolvedValue({ ...base, hasPicture: false, matchesCurrent: false });
    set.mockResolvedValue({ ...base, hasPicture: true, matchesCurrent: true, pictureVpa: 'syntheticshop@okbank', imageDataUrl: PNG, width: 300, height: 300 });
    await act(async () => { root.render(<UpiQrPanel shops={shops} />); });
    await flush();
    expect(get).toHaveBeenCalledWith('s1');
    expect(box.textContent).toContain('No picture for this shop.');
    expect(button('Save picture').disabled).toBe(true);

    const input = box.querySelector('input[aria-label="QR picture file"]') as HTMLInputElement;
    const file = new File([new Uint8Array([0x89, 0x50, 0x4e, 0x47])], 'qr.png', { type: 'image/png' });
    Object.defineProperty(input, 'files', { value: [file] });
    await act(async () => { input.dispatchEvent(new Event('change', { bubbles: true })); });
    expect(button('Save picture').disabled).toBe(true);           // the UPI ID is not typed yet
    await act(async () => { setValue(box.querySelector('input[aria-label="UPI ID on the picture"]') as HTMLInputElement, ' syntheticshop@okbank '); });
    await act(async () => { button('Save picture').click(); });
    await until(() => !!box.querySelector('img'));
    expect(set).toHaveBeenCalledWith('s1', 'iVBORw==', 'syntheticshop@okbank');
    expect(box.querySelector('img')?.getAttribute('alt')).toBe('UPI QR for syntheticshop@okbank');
  });

  it('refuses a file that is not PNG/JPEG before sending', async () => {
    get.mockResolvedValue({ ...base, hasPicture: false, matchesCurrent: false });
    await act(async () => { root.render(<UpiQrPanel shops={shops} />); });
    await flush();
    const input = box.querySelector('input[aria-label="QR picture file"]') as HTMLInputElement;
    Object.defineProperty(input, 'files', { value: [new File(['<svg/>'], 'qr.svg', { type: 'image/svg+xml' })] });
    await act(async () => { input.dispatchEvent(new Event('change', { bubbles: true })); });
    await act(async () => { setValue(box.querySelector('input[aria-label="UPI ID on the picture"]') as HTMLInputElement, 'syntheticshop@okbank'); });
    await act(async () => { button('Save picture').click(); });
    await until(() => !!box.querySelector('[role="alert"]'));
    expect(set).not.toHaveBeenCalled();
    expect(box.querySelector('[role="alert"]')?.textContent).toBe('Choose a PNG or JPEG picture.');
  });

  it('warns the owner when the UPI ID changed since the upload; removal needs a reason', async () => {
    get.mockResolvedValue({ ...base, currentVpa: 'newshop@okbank', hasPicture: true, matchesCurrent: false, pictureVpa: 'syntheticshop@okbank', imageDataUrl: PNG });
    remove.mockResolvedValue({ ...base, hasPicture: false, matchesCurrent: false });
    await act(async () => { root.render(<UpiQrPanel shops={shops} />); });
    await flush();
    expect(box.querySelector('[data-testid="upi-qr-mismatch"]')).not.toBeNull();
    expect(button('Remove picture').disabled).toBe(true);
    await act(async () => { setValue(box.querySelector('input[aria-label="Reason to remove the picture"]') as HTMLInputElement, 'Bank changed'); });
    await act(async () => { button('Remove picture').click(); });
    await flush();
    expect(remove).toHaveBeenCalledWith('s1', 'Bank changed');
  });

  it('the counter shows the picture only with a UPI payment and always with the UPI ID written next to it', async () => {
    const payee = { vpa: 'syntheticshop@okbank', name: 'Synthetic Paints A', qrDataUrl: PNG };
    await act(async () => { root.render(<PaymentCapturePanel grandTotal={500} splits={[{ id: '1', paymentMode: 'Cash', amount: 500 }]} onChange={() => {}} upiPayee={payee} />); });
    expect(box.querySelector('[data-testid="upi-qr-image"]')).toBeNull();
    await act(async () => { root.render(<PaymentCapturePanel grandTotal={500} splits={[{ id: '1', paymentMode: 'UPI', amount: 500 }]} onChange={() => {}} upiPayee={payee} />); });
    expect(box.querySelector('[data-testid="upi-qr-image"]')?.getAttribute('src')).toBe(PNG);
    const text = box.querySelector('[data-testid="upi-payee"]')!.textContent!;
    expect(text).toContain('syntheticshop@okbank');
    expect(text).toContain('not a bank check');
    // No picture for this UPI ID: only the text.
    await act(async () => { root.render(<PaymentCapturePanel grandTotal={500} splits={[{ id: '1', paymentMode: 'UPI', amount: 500 }]} onChange={() => {}} upiPayee={{ ...payee, qrDataUrl: null }} />); });
    expect(box.querySelector('[data-testid="upi-qr-image"]')).toBeNull();
  });
});
