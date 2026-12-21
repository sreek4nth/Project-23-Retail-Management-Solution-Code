// W3 slice 1 (GAP-W2-009): the goods receipt form offers the shops and godowns, starts on the main
// place and sends the chosen place; without shops it sends no place (C4 behaviour).
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import GoodsReceiptFormPage from './GoodsReceiptFormPage';
import type { StockPlace } from '../../types/stockPlaces';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

let places: StockPlace[] = [];
const create = vi.fn();
vi.mock('../../services/stock/stockPlacesService', async (importOriginal) => {
  const real = await importOriginal<typeof import('../../services/stock/stockPlacesService')>();
  return { ...real, stockPlacesService: { places: () => Promise.resolve({ data: places }) } };
});
vi.mock('../../services/purchaseOrders/purchaseOrderService', () => ({
  purchaseOrderService: {
    getById: () => Promise.resolve({
      purchaseOrderId: 'po1', poNumber: 'PO-001', supplierName: 'Demo Paint Distributors', status: 'Approved',
      lineItems: [{ purchaseOrderLineItemId: 'l1', sku: 'EMU-4L-WHT', pendingQuantity: 20, expectedCostPrice: 100, enteredUnitCode: null, enteredUnitFactor: null }],
    }),
  },
}));
vi.mock('../../services/purchaseOrders/goodsReceiptService', () => ({
  goodsReceiptService: { create: (...a: unknown[]) => create(...a) },
}));

let root: Root;
let box: HTMLDivElement;
beforeEach(() => {
  create.mockReset();
  create.mockResolvedValue({ purchaseOrderId: 'po1' });
  box = document.createElement('div');
  document.body.appendChild(box);
  root = createRoot(box);
});
afterEach(() => { act(() => root.unmount()); box.remove(); });

async function render() {
  await act(async () => {
    root.render(
      <MemoryRouter initialEntries={['/purchase-orders/po1/receive']}>
        <Routes>
          <Route path="/purchase-orders/:purchaseOrderId/receive" element={<GoodsReceiptFormPage />} />
          <Route path="/purchase-orders/:purchaseOrderId" element={<p>PO page</p>} />
        </Routes>
      </MemoryRouter>);
  });
}
const submit = () => Array.from(box.querySelectorAll('button')).find(b => b.textContent === 'Post Goods Receipt')!;

describe('GoodsReceiptFormPage receiving place (W3 slice 1)', () => {
  it('starts on the main place and sends the chosen godown', async () => {
    places = [
      { kind: 'Shop', locationId: 's1', shopId: 's1', code: 'S1', name: 'Main shop', label: 'S1 – Main shop', isDefault: true },
      { kind: 'Godown', locationId: 'g2', shopId: 's2', code: 'G2', name: 'Town godown', label: 'G2 – Town godown (godown of S2)', isDefault: false },
    ];
    await render();
    const select = box.querySelector<HTMLSelectElement>('#receiving-place')!;
    expect(select.value).toBe('Shop:s1');
    expect(select.textContent).toContain('S1 – Main shop (main)');

    await act(async () => {
      Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, 'value')!.set!.call(select, 'Godown:g2');
      select.dispatchEvent(new Event('change', { bubbles: true }));
    });
    await act(async () => { submit().click(); });

    expect(create).toHaveBeenCalledTimes(1);
    expect(create.mock.calls[0][0]).toBe('po1');
    expect(create.mock.calls[0][1]).toMatchObject({
      receivingKind: 'Godown', receivingLocationId: 'g2',
      lineItems: [{ purchaseOrderLineItemId: 'l1', receivedQuantity: 20, actualCostPrice: 100 }],
    });
  });

  it('without shops shows no place and sends none', async () => {
    places = [];
    await render();
    expect(box.querySelector('#receiving-place')).toBeNull();
    await act(async () => { submit().click(); });
    expect(create).toHaveBeenCalledTimes(1);
    expect(create.mock.calls[0][1].receivingKind).toBeUndefined();
    expect(create.mock.calls[0][1].receivingLocationId).toBeUndefined();
  });
});
