// W2 slice 8c (NR-14): a count is sent for approval; a manager sees the differences and approves.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import StockCountsPage, { toCountLines } from './StockCountsPage';
import type { StockCount } from '../../types/stockPlaces';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const waiting: StockCount = {
  stockCountId: 'c1', countNumber: 'CNT/26-27/0001', kind: 'Godown', locationId: 'g1', placeLabel: 'G1 – Back godown (godown of S1)',
  status: 'Submitted', countedByUserId: 'u2', countedByName: 'Demo Counter', submittedAt: '2026-12-21T10:00:00Z',
  lines: [{ lineNumber: 1, productVariantId: 'v1', productName: 'Wall putty', sku: 'PUT-1KG', systemQuantity: 4, countedQuantity: 3, difference: -1 }],
};
const submitCount = vi.fn();
const approveCount = vi.fn();
vi.mock('../../services/stock/stockPlacesService', async (importOriginal) => {
  const real = await importOriginal<typeof import('../../services/stock/stockPlacesService')>();
  return {
    ...real,
    stockPlacesService: {
      places: () => Promise.resolve({ data: [{ kind: 'Godown', locationId: 'g1', shopId: 's1', code: 'G1', name: 'Back godown', label: 'G1 – Back godown (godown of S1)', isDefault: false }] }),
      counts: () => Promise.resolve({ data: { items: [waiting], totalCount: 1, page: 1, pageSize: 25 } }),
      submitCount: (...a: unknown[]) => submitCount(...a),
      approveCount: (...a: unknown[]) => approveCount(...a),
      rejectCount: vi.fn(),
    },
  };
});
vi.mock('../../auth/useAuth', () => ({ useAuth: () => ({ user: { role: 'StoreManager' } }) }));
vi.mock('../../components/billing/ProductSearchPanel', () => ({
  default: ({ onSelect }: { onSelect: (i: unknown) => void }) => (
    <button type="button" onClick={() => onSelect({ productVariantId: 'v1', productName: 'Wall putty', sku: 'PUT-1KG' })}>pick putty</button>
  ),
}));

let root: Root;
let box: HTMLDivElement;
beforeEach(() => { submitCount.mockReset(); approveCount.mockReset(); box = document.createElement('div'); root = createRoot(box); });
afterEach(() => act(() => root.unmount()));

function choose(label: string, value: string) {
  const el = box.querySelector<HTMLInputElement | HTMLSelectElement>(`[aria-label="${label}"]`)!;
  const proto = el instanceof HTMLSelectElement ? HTMLSelectElement.prototype : HTMLInputElement.prototype;
  Object.getOwnPropertyDescriptor(proto, 'value')!.set!.call(el, value);
  el.dispatchEvent(new Event(el instanceof HTMLSelectElement ? 'change' : 'input', { bubbles: true }));
}
const button = (text: string) => Array.from(box.querySelectorAll('button')).find((b) => b.textContent === text)!;

describe('StockCountsPage (W2 slice 8c)', () => {
  it('needs a counted quantity for each item (0 is allowed)', () => {
    expect(toCountLines([{ productVariantId: 'v1', productName: 'P', sku: 'PUT-1KG', counted: '' }]))
      .toEqual({ error: 'Enter the counted quantity for PUT-1KG (0 or more).' });
    expect(toCountLines([{ productVariantId: 'v1', productName: 'P', sku: 'PUT-1KG', counted: '0' }]))
      .toEqual({ lines: [{ productVariantId: 'v1', countedQuantity: 0 }] });
  });

  it('sends the count for approval', async () => {
    submitCount.mockResolvedValue({ data: { ...waiting, stockCountId: 'c2', countNumber: 'CNT/26-27/0002' } });
    await act(async () => { root.render(<StockCountsPage />); });
    await act(async () => { choose('Counted at', 'Godown:g1'); button('pick putty').click(); });
    await act(async () => { choose('Counted PUT-1KG', '3'); });
    await act(async () => { button('Send for approval').click(); });
    expect(submitCount).toHaveBeenCalledWith({ kind: 'Godown', locationId: 'g1', note: undefined, lines: [{ productVariantId: 'v1', countedQuantity: 3 }] });
    expect(box.textContent).toContain('CNT/26-27/0002 sent for approval. Stock changes only after approval.');
  });

  it('shows the differences and lets a manager approve', async () => {
    approveCount.mockResolvedValue({ data: { ...waiting, status: 'Approved' } });
    await act(async () => { root.render(<StockCountsPage />); });
    await act(async () => { box.querySelector<HTMLButtonElement>('[data-testid="count-CNT/26-27/0001"] button')!.click(); });
    expect(box.querySelector('[data-testid="count-CNT/26-27/0001"]')!.textContent).toContain('-1');
    await act(async () => { button('Approve').click(); });
    expect(approveCount).toHaveBeenCalledWith('c1');
    expect(box.textContent).toContain('CNT/26-27/0001: approved.');
  });
});
