// W7-4 (GAP-W7-003): barcodes of an existing item - add (also in a pack unit), correct, remove, server refusals,
// read-only for a cashier.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { AxiosError, type AxiosResponse } from 'axios';
import { variantBarcodeService } from '../../services/catalog/variantBarcodeService';
import { variantUnitService } from '../../services/catalog/variantUnitService';
import VariantBarcodesPanel from './VariantBarcodesPanel';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../../services/catalog/variantUnitService', () => ({ variantUnitService: { getAll: vi.fn() } }));
vi.mock('../../services/catalog/variantBarcodeService', () => ({
  variantBarcodeService: { getAll: vi.fn(), add: vi.fn(), correct: vi.fn(), remove: vi.fn() },
}));

const basePcs = { id: 'r1', unitId: 'u-pcs', code: 'PCS', name: 'Pieces', decimalPlaces: 0, factor: 1, isBase: true };
const box12 = { id: 'r2', unitId: 'u-box', code: 'BOX', name: 'Box', decimalPlaces: 0, factor: 12, isBase: false };
const plain = { id: 'b1', barcode: '0089012345', unitId: null, unitCode: null, factor: 1, note: null };
const pack = { id: 'b2', barcode: 'BOX-PUTTY', unitId: 'u-box', unitCode: 'BOX', factor: 12, note: 'carton' };

let root: Root;
let box: HTMLDivElement;
const button = (text: string) => Array.from(box.querySelectorAll('button')).find((b) => b.textContent === text)!;
const input = (label: string) => box.querySelector(`input[aria-label="${label}"]`) as HTMLInputElement;
const typeIn = async (el: HTMLInputElement, text: string) => {
  const setValue = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!;
  await act(async () => {
    setValue.call(el, text);
    el.dispatchEvent(new Event('input', { bubbles: true }));
  });
};
const choose = async (label: string, value: string) => {
  const el = box.querySelector(`select[aria-label="${label}"]`) as HTMLSelectElement;
  await act(async () => {
    el.value = value;
    el.dispatchEvent(new Event('change', { bubbles: true }));
  });
};
const show = (canChange = true) =>
  act(async () => root.render(
    <VariantBarcodesPanel productId="p1" variantId="v1" sku="PUTTY-1KG" canChange={canChange} onClose={() => {}} />,
  ));

beforeEach(() => {
  vi.mocked(variantUnitService.getAll).mockReset().mockResolvedValue({ data: [basePcs, box12] } as never);
  vi.mocked(variantBarcodeService.getAll).mockReset().mockResolvedValue({ data: [] } as never);
  vi.mocked(variantBarcodeService.add).mockReset().mockResolvedValue({ data: [plain] } as never);
  vi.mocked(variantBarcodeService.correct).mockReset();
  vi.mocked(variantBarcodeService.remove).mockReset().mockResolvedValue({ data: [] } as never);
  box = document.createElement('div');
  document.body.appendChild(box);
  root = createRoot(box);
});

afterEach(() => {
  act(() => root.unmount());
  box.remove();
});

describe('VariantBarcodesPanel', () => {
  it('adds a barcode to an existing item (trimmed, base unit by default)', async () => {
    await show();
    expect(box.textContent).toContain('No barcode yet');
    await typeIn(input('New barcode'), '  0089012345 ');
    await act(async () => button('Add barcode').click());
    expect(variantBarcodeService.add).toHaveBeenCalledWith('p1', 'v1', { barcode: '0089012345', unitId: null, note: null });
    expect(box.textContent).toContain('0089012345');
    expect(box.textContent).toContain('1 PCS');
    expect(box.textContent).toContain('Barcode 0089012345 added.');
  });

  it('adds a pack barcode that sells 1 BOX', async () => {
    vi.mocked(variantBarcodeService.add).mockResolvedValue({ data: [pack] } as never);
    await show();
    await typeIn(input('New barcode'), 'BOX-PUTTY');
    await choose('Unit of the new barcode', 'u-box');
    await typeIn(input('Note of the new barcode'), 'carton');
    await act(async () => button('Add barcode').click());
    expect(variantBarcodeService.add).toHaveBeenCalledWith('p1', 'v1', { barcode: 'BOX-PUTTY', unitId: 'u-box', note: 'carton' });
    expect(box.textContent).toContain('1 BOX (= 12 PCS)');
  });

  it('shows the server reason for a duplicate barcode and keeps the typed value', async () => {
    const response = { status: 409, data: { error: '0089012345 is already the barcode of PRIMER-1L. One barcode can belong to one item only.' } } as AxiosResponse;
    vi.mocked(variantBarcodeService.add).mockRejectedValue(new AxiosError('409', '409', undefined, undefined, response));
    await show();
    await typeIn(input('New barcode'), '0089012345');
    await act(async () => button('Add barcode').click());
    expect(box.querySelector('[role="alert"]')!.textContent).toContain('already the barcode of PRIMER-1L');
    expect(input('New barcode').value).toBe('0089012345');
  });

  it('corrects a wrong barcode', async () => {
    vi.mocked(variantBarcodeService.getAll).mockResolvedValue({ data: [plain] } as never);
    vi.mocked(variantBarcodeService.correct).mockResolvedValue({ data: [{ ...plain, barcode: '0089012346' }] } as never);
    await show();
    await act(async () => button('Correct').click());
    await typeIn(input('Correct barcode 0089012345'), '0089012346');
    await act(async () => button('Save').click());
    expect(variantBarcodeService.correct).toHaveBeenCalledWith('p1', 'v1', 'b1', { barcode: '0089012346', unitId: null, note: null });
    expect(box.textContent).toContain('Barcode corrected to 0089012346.');
  });

  it('removes a barcode only after confirming', async () => {
    vi.mocked(variantBarcodeService.getAll).mockResolvedValue({ data: [plain, pack] } as never);
    await show();
    const removeButtons = Array.from(box.querySelectorAll('button')).filter((b) => b.textContent === 'Remove');
    await act(async () => removeButtons[1].click());
    expect(variantBarcodeService.remove).not.toHaveBeenCalled();
    await act(async () => button('Yes, remove BOX-PUTTY').click());
    expect(variantBarcodeService.remove).toHaveBeenCalledWith('p1', 'v1', 'b2');
  });

  it('shows barcodes without change buttons to a cashier', async () => {
    vi.mocked(variantBarcodeService.getAll).mockResolvedValue({ data: [plain, pack] } as never);
    await show(false);
    expect(box.textContent).toContain('BOX-PUTTY');
    expect(box.querySelector('form')).toBeNull();
    expect(button('Remove')).toBeUndefined();
    expect(button('Correct')).toBeUndefined();
  });
});
