// W3 slice 4 (NR-17): supplier terms are shown and saved; half-given cash-discount terms are refused.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import SupplierTermsPanel from './SupplierTermsPanel';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const getTerms = vi.fn();
const setTerms = vi.fn();
vi.mock('../../services/supplierBills/supplierBillService', () => ({
  supplierBillService: { getTerms: (...a: unknown[]) => getTerms(...a), setTerms: (...a: unknown[]) => setTerms(...a) },
}));

let root: Root;
let box: HTMLDivElement;
beforeEach(() => { getTerms.mockReset(); setTerms.mockReset(); box = document.createElement('div'); root = createRoot(box); });
afterEach(() => act(() => root.unmount()));
function set(label: string, value: string) {
  const el = box.querySelector<HTMLInputElement>(`[aria-label="${label}"]`)!;
  Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(el, value);
  el.dispatchEvent(new Event('input', { bubbles: true }));
}
const save = () => Array.from(box.querySelectorAll('button')).find(b => b.textContent === 'Save terms')!;

describe('SupplierTermsPanel (W3 slice 4)', () => {
  it('loads, checks and saves the terms', async () => {
    getTerms.mockResolvedValue({ supplierId: 's1', creditDays: 30, cashDiscountPercent: null, cashDiscountDays: null });
    setTerms.mockResolvedValue({});
    await act(async () => { root.render(<SupplierTermsPanel supplierId="s1" />); });
    expect(box.querySelector<HTMLInputElement>('[aria-label="Credit days"]')!.value).toBe('30');

    await act(async () => { set('Cash discount %', '2'); });
    await act(async () => { save().click(); });
    expect(setTerms).not.toHaveBeenCalled();
    expect(box.textContent).toContain('Give both the cash discount % and its days, or neither.');

    await act(async () => { set('Cash discount days', '10'); });
    await act(async () => { save().click(); });
    expect(setTerms).toHaveBeenCalledWith('s1', { creditDays: 30, cashDiscountPercent: 2, cashDiscountDays: 10 });
    expect(box.textContent).toContain('posted bills keep their own');
  });
});
