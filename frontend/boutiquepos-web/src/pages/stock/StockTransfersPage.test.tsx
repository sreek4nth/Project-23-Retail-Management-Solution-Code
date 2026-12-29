// W2 slice 8b (NR-14): the transfer screen checks the input, sends from / to / lines, and shows the result.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import StockTransfersPage, { toTransferLines } from './StockTransfersPage';
import type { StockPlace } from '../../types/stockPlaces';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const places: StockPlace[] = [
  { kind: 'Shop', locationId: 's1', shopId: 's1', code: 'S1', name: 'Main shop', label: 'S1 – Main shop', isDefault: true },
  { kind: 'Godown', locationId: 'g1', shopId: 's1', code: 'G1', name: 'Back godown', label: 'G1 – Back godown (godown of S1)', isDefault: false },
];
const postTransfer = vi.fn();
let transfersFail = false;
vi.mock('../../services/stock/stockPlacesService', async (importOriginal) => {
  const real = await importOriginal<typeof import('../../services/stock/stockPlacesService')>();
  return {
    ...real,
    stockPlacesService: {
      places: () => Promise.resolve({ data: places }),
      transfers: () => transfersFail ? Promise.reject(new Error('down'))
        : Promise.resolve({ data: { items: [], totalCount: 0, page: 1, pageSize: 25 } }),
      postTransfer: (...a: unknown[]) => postTransfer(...a),
    },
  };
});
// The search panel adds one item when rendered (stands in for picking it).
vi.mock('../../components/billing/ProductSearchPanel', () => ({
  default: ({ onSelect }: { onSelect: (i: unknown) => void }) => (
    <button type="button" onClick={() => onSelect({ productVariantId: 'v1', productName: 'Wall putty', sku: 'PUT-1KG' })}>pick putty</button>
  ),
}));

let root: Root;
let box: HTMLDivElement;
beforeEach(() => { postTransfer.mockReset(); transfersFail = false; box = document.createElement('div'); root = createRoot(box); });
afterEach(() => act(() => root.unmount()));

function choose(label: string, value: string) {
  const el = box.querySelector<HTMLInputElement | HTMLSelectElement>(`[aria-label="${label}"]`)!;
  const proto = el instanceof HTMLSelectElement ? HTMLSelectElement.prototype : HTMLInputElement.prototype;
  Object.getOwnPropertyDescriptor(proto, 'value')!.set!.call(el, value);
  el.dispatchEvent(new Event(el instanceof HTMLSelectElement ? 'change' : 'input', { bubbles: true }));
}
const button = (text: string) => Array.from(box.querySelectorAll('button')).find((b) => b.textContent === text)!;

describe('StockTransfersPage (W2 slice 8b)', () => {
  it('checks quantities before sending', () => {
    expect(toTransferLines([])).toEqual({ error: 'Add at least one item.' });
    expect(toTransferLines([{ productVariantId: 'v1', productName: 'P', sku: 'PUT-1KG', quantity: '0' }]))
      .toEqual({ error: 'Enter a quantity above zero for PUT-1KG.' });
    expect(toTransferLines([{ productVariantId: 'v1', productName: 'P', sku: 'PUT-1KG', quantity: '2.5' }]))
      .toEqual({ lines: [{ productVariantId: 'v1', quantity: 2.5 }] });
  });

  it('sends from, to and lines, then shows the transfer number', async () => {
    postTransfer.mockResolvedValue({ transferNumber: 'TRF/26-27/0001', fromLabel: 'S1 – Main shop', toLabel: 'G1 – Back godown (godown of S1)', lines: [] });
    await act(async () => { root.render(<StockTransfersPage />); });
    await act(async () => {
      choose('From', 'Shop:s1');
      choose('To', 'Godown:g1');
      button('pick putty').click();
    });
    await act(async () => { choose('Quantity PUT-1KG', '4'); });
    await act(async () => { button('Move stock').click(); });
    expect(postTransfer).toHaveBeenCalledWith({
      fromKind: 'Shop', fromLocationId: 's1', toKind: 'Godown', toLocationId: 'g1', note: undefined,
      lines: [{ productVariantId: 'v1', quantity: 4 }],
    });
    expect(box.textContent).toContain('Moved: TRF/26-27/0001 (S1 – Main shop → G1 – Back godown (godown of S1)).');
  });

  it('does not send when from and to are the same place', async () => {
    await act(async () => { root.render(<StockTransfersPage />); });
    await act(async () => {
      choose('From', 'Shop:s1');
      choose('To', 'Shop:s1');
      button('pick putty').click();
    });
    await act(async () => { button('Move stock').click(); });
    expect(postTransfer).not.toHaveBeenCalled();
    expect(box.textContent).toContain('Choose two different places.');
  });

  // P1 (productization): a list that did not load says so, and never says "No transfers yet".
  it('says when the transfer list could not be loaded', async () => {
    transfersFail = true;
    await act(async () => { root.render(<StockTransfersPage />); });
    expect(box.querySelector('[role="alert"]')!.textContent).toContain('Transfers could not be loaded');
    expect(box.textContent).not.toContain('No transfers yet');
  });
});
