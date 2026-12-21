// W3 slice 2 (check W3-01): the direct purchase screen checks the lines, suggests the tax only as a
// help (the amount on the bill is what is sent), and sends supplier, bill, place and lines.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import DirectPurchasePage, { suggestedTax, toDirectPurchaseLines } from './DirectPurchasePage';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const post = vi.fn();
vi.mock('../../services/purchasing/directPurchaseService', () => ({ directPurchaseService: { post: (...a: unknown[]) => post(...a) } }));
vi.mock('../../services/supplier/supplierService', () => ({
  supplierService: { getAll: () => Promise.resolve([{ supplierId: 'sup1', supplierCode: 'SUP-1', name: 'Demo Paint Distributors', isActive: true }]) },
}));
vi.mock('../../services/stock/stockPlacesService', async (importOriginal) => {
  const real = await importOriginal<typeof import('../../services/stock/stockPlacesService')>();
  return {
    ...real,
    stockPlacesService: {
      places: () => Promise.resolve({ data: [
        { kind: 'Shop', locationId: 's1', shopId: 's1', code: 'S1', name: 'Main shop', label: 'S1 – Main shop', isDefault: true },
        { kind: 'Godown', locationId: 'g2', shopId: 's2', code: 'G2', name: 'Town godown', label: 'G2 – Town godown (godown of S2)', isDefault: false },
      ] }),
    },
  };
});
vi.mock('../../components/catalog/VariantPicker', () => ({
  variantLabel: (v: { productName: string; sku: string }) => `${v.productName} — ${v.sku}`,
  default: ({ onSelect }: { onSelect: (i: unknown) => void }) => (
    <button type="button" onClick={() => onSelect({ productVariantId: 'v1', productName: 'Demo emulsion 4L', sku: 'EMU-4L-WHT' })}>pick emulsion</button>
  ),
}));

let root: Root;
let box: HTMLDivElement;
beforeEach(() => { post.mockReset(); box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box); });
afterEach(() => { act(() => root.unmount()); box.remove(); });

function set(selector: string, value: string) {
  const el = box.querySelector<HTMLInputElement | HTMLSelectElement>(selector)!;
  const proto = el instanceof HTMLSelectElement ? HTMLSelectElement.prototype : HTMLInputElement.prototype;
  Object.getOwnPropertyDescriptor(proto, 'value')!.set!.call(el, value);
  el.dispatchEvent(new Event(el instanceof HTMLSelectElement ? 'change' : 'input', { bubbles: true }));
}
const button = (text: string) => Array.from(box.querySelectorAll('button')).find(b => b.textContent === text)!;

describe('DirectPurchasePage (W3 slice 2)', () => {
  it('checks lines and suggests tax only as a help', () => {
    expect(toDirectPurchaseLines([])).toEqual({ error: 'Add at least one item.' });
    const row = { productVariantId: 'v1', label: 'EMU', quantity: '2.5', unitCost: '100', taxRate: '18', taxAmount: '45' };
    expect(toDirectPurchaseLines([row])).toEqual({ error: 'Enter a whole quantity above zero for EMU.' });
    expect(toDirectPurchaseLines([{ ...row, quantity: '12', taxAmount: '' }])).toEqual({ error: 'Enter the tax amount printed on the bill for EMU (2 decimals).' });
    expect(toDirectPurchaseLines([{ ...row, quantity: '12', taxAmount: '216' }]))
      .toEqual({ lines: [{ productVariantId: 'v1', quantity: 12, unitCost: 100, taxRate: 18, taxAmount: 216 }] });
    expect(suggestedTax('12', '100', '18')).toBe('216.00');
    expect(suggestedTax('3', '33.33', '18')).toBe('18.00');
  });

  it('sends supplier, bill, place and the tax typed from the bill', async () => {
    post.mockResolvedValue({ purchaseOrderId: 'po9', purchaseNumber: 'DP/26-27/0001', receiptNumber: 'GRN-001', billNumber: 'DPD/3001', grandTotal: 1416, receivingLabel: 'G2 – Town godown (godown of S2)' });
    await act(async () => { root.render(<MemoryRouter><DirectPurchasePage /></MemoryRouter>); });
    await act(async () => {
      set('#dp-supplier', 'sup1');
      set('#dp-bill', 'DPD/3001');
      set('#dp-place', 'Godown:g2');
      button('pick emulsion').click();
    });
    await act(async () => {
      set('[aria-label="Quantity Demo emulsion 4L — EMU-4L-WHT"]', '12');
      set('[aria-label="Cost Demo emulsion 4L — EMU-4L-WHT"]', '100');
      set('[aria-label="GST Demo emulsion 4L — EMU-4L-WHT"]', '18');
    });
    const tax = box.querySelector<HTMLInputElement>('[aria-label="Tax Demo emulsion 4L — EMU-4L-WHT"]')!;
    expect(tax.value).toBe('216.00');
    await act(async () => { set('[aria-label="Tax Demo emulsion 4L — EMU-4L-WHT"]', '215.99'); });
    expect(box.querySelector('[data-testid="dp-totals"]')!.textContent).toContain('1,415.99');

    await act(async () => { button('Post purchase').click(); });
    expect(post).toHaveBeenCalledTimes(1);
    expect(post.mock.calls[0][0]).toMatchObject({
      supplierId: 'sup1', billNumber: 'DPD/3001', receivingKind: 'Godown', receivingLocationId: 'g2',
      lines: [{ productVariantId: 'v1', quantity: 12, unitCost: 100, taxRate: 18, taxAmount: 215.99 }],
    });
    expect(box.textContent).toContain('Posted DP/26-27/0001: receipt GRN-001 at G2 – Town godown (godown of S2), supplier bill DPD/3001');
  });

  it('does not send without a supplier or bill number', async () => {
    await act(async () => { root.render(<MemoryRouter><DirectPurchasePage /></MemoryRouter>); });
    await act(async () => { button('Post purchase').click(); });
    expect(post).not.toHaveBeenCalled();
    expect(box.textContent).toContain('Choose the supplier.');
  });
});
