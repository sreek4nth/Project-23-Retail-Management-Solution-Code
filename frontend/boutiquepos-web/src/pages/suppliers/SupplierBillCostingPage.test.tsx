// W3 slice 3 (check W3-01): the costing worksheet shows the amount due from its parts, the frozen
// allocation and the check that landed values + GST left out + remainder = amount due.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import SupplierBillCostingPage from './SupplierBillCostingPage';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const getCosting = vi.fn();
vi.mock('../../services/supplierBills/supplierBillService', () => ({ supplierBillService: { getCosting: (...a: unknown[]) => getCosting(...a) } }));
// W3 slice 4: the settlement panel has its own tests.
vi.mock('../../components/suppliers/SupplierBillSettlementPanel', () => ({ default: () => null }));

let root: Root;
let box: HTMLDivElement;
beforeEach(() => { getCosting.mockReset(); box = document.createElement('div'); root = createRoot(box); });
afterEach(() => act(() => root.unmount()));

const line = (sku: string, over: object) => ({
  lineNumber: 1, productVariantId: sku, sku, productName: 'Synthetic', billedQuantity: 10, freeQuantity: 0, billedUnitCost: 100,
  lineSubTotal: 1000, lineDiscountAmount: 0, lineTaxRatePercent: 18, lineTaxAmount: 180, lineTotal: 1180, ...over,
});

async function render() {
  await act(async () => {
    root.render(<MemoryRouter initialEntries={['/supplier-bills/b1/costing']}><Routes>
      <Route path="/supplier-bills/:supplierBillId/costing" element={<SupplierBillCostingPage />} /></Routes></MemoryRouter>);
  });
}

describe('SupplierBillCostingPage (W3 slice 3)', () => {
  it('shows the frozen allocation and a zero difference', async () => {
    getCosting.mockResolvedValue({
      supplierBillId: 'b1', billNumber: 'DPD/C1', supplierName: 'Synthetic Paint Distributors', billDate: '2026-12-21', state: 'Posted',
      subTotal: 1160, taxTotal: 208.8, billDiscountAmount: 50, freightAmount: 35, otherChargesAmount: 0, roundingAmount: 0.2, grandTotal: 1354,
      costingPolicy: 'free_goods_cost=spread; charges_allocation=by_value; gst_in_cost=recoverable; allocation_remainder=separate',
      costingStatus: 'Allocated; stock value not adjusted (DEC-04h)', allocationRemainder: 0.2, isAllocated: true, reconciledTotal: 1354, difference: 0,
      lines: [
        line('SEMU-4L', { freeQuantity: 2, allocatedBillDiscount: 43.1, allocatedCharges: 30.17, includedTax: 0, allocatedRemainder: 0, landedValue: 987.07, landedUnitCost: 82.2558 }),
        line('SPUT-1KG', { lineNumber: 2, billedQuantity: 5, billedUnitCost: 33.33, lineSubTotal: 166.65, lineDiscountAmount: 6.65, lineTaxAmount: 28.8, lineTotal: 188.8,
          allocatedBillDiscount: 6.9, allocatedCharges: 4.83, includedTax: 0, allocatedRemainder: 0, landedValue: 157.93, landedUnitCost: 31.586 }),
      ],
    });
    await render();
    expect(getCosting).toHaveBeenCalledWith('b1');
    expect(box.querySelector('[data-testid="grand-total"]')!.textContent).toBe('₹1,354.00');
    expect(box.querySelector('[data-testid="reconciled-total"]')!.textContent).toBe('₹1,354.00');
    expect(box.querySelector('[data-testid="difference"]')!.textContent).toBe('₹0.00');
    expect(box.querySelector('[data-testid="landed-unit-SEMU-4L"]')!.textContent).toBe('₹82.2558');
    expect(box.textContent).toContain('not approved yet (DEC-04)');
  });

  it('says when nothing was allocated', async () => {
    getCosting.mockResolvedValue({
      supplierBillId: 'b1', billNumber: 'DPD/C2', supplierName: 'S', billDate: '2026-12-21', state: 'Posted',
      subTotal: 1000, taxTotal: 180, billDiscountAmount: 0, freightAmount: 0, otherChargesAmount: 0, roundingAmount: 0, grandTotal: 1180,
      costingStatus: 'Not allocated: costing rule not set - purchase.gst_in_cost (DEC-04d)', isAllocated: false, lines: [line('SEMU-4L', {})],
    });
    await render();
    expect(box.querySelector('[data-testid="costing-status"]')!.textContent).toContain('Not allocated: costing rule not set');
    expect(box.querySelector('[data-testid="reconciled-total"]')).toBeNull();
    expect(box.querySelector('[data-testid="landed-unit-SEMU-4L"]')!.textContent).toBe('—');
    expect(box.textContent).not.toContain('-0.00');   // W3-10 manual check: no minus on a zero discount
  });
});
