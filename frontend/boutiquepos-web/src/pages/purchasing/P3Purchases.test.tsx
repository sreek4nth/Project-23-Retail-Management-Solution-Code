// P3 (productization): the purchase screens in the design-package layout, rebuilt here. The purchase list offers
// the other purchase screens; the direct purchase and supplier document screens say how a bill for a purchase
// order is posted (from its goods receipt, so stock is not added twice); the review list names how a bill was read.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import PurchaseOrdersPage from '../purchaseOrders/PurchaseOrdersPage';
import DirectPurchasePage from './DirectPurchasePage';
import SupplierDocumentsPage from './SupplierDocumentsPage';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../../services/purchaseOrders/purchaseOrderService', () => ({
  purchaseOrderService: { getAll: () => Promise.resolve([
    { purchaseOrderId: 'po2', poNumber: 'PO-002', supplierId: 's1', supplierName: 'Synthetic supplier', status: 'Approved', orderDate: '2026-12-28', totalExpectedCost: 44100, lineItemCount: 2 }]) },
}));
vi.mock('../../services/supplier/supplierService', () => ({ supplierService: { getAll: () => Promise.resolve([]) } }));
vi.mock('../../services/stock/stockPlacesService', async (importOriginal) => {
  const real = await importOriginal<typeof import('../../services/stock/stockPlacesService')>();
  return { ...real, stockPlacesService: { places: () => Promise.resolve({ data: [] }) } };
});
vi.mock('../../services/purchasing/directPurchaseService', () => ({ directPurchaseService: { post: vi.fn() } }));
vi.mock('../../components/catalog/VariantPicker', () => ({ variantLabel: () => '', default: () => null }));
vi.mock('../../services/purchasing/supplierDocumentService', async (importOriginal) => {
  const real = await importOriginal<typeof import('../../services/purchasing/supplierDocumentService')>();
  return { ...real, supplierDocumentService: { list: () => Promise.resolve({ totalCount: 2, statusCounts: { ReviewRequired: 1, Received: 1 }, items: [
    { documentId: 'd1', fileName: 'bill.pdf', status: 'ReviewRequired', extractionMethod: 'PdfText', draftVersion: 1, createdAt: '2026-12-30T05:00:00Z', lineCount: 3 },
    { documentId: 'd2', fileName: 'photo.jpg', status: 'Received', extractionMethod: 'Ocr', draftVersion: 1, createdAt: '2026-12-30T06:00:00Z' }] }) } };
});

let root: Root;
let box: HTMLDivElement;
beforeEach(() => { box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box); });
afterEach(() => { act(() => root.unmount()); box.remove(); });
const show = async (el: React.ReactElement) => {
  await act(async () => root.render(<MemoryRouter>{el}</MemoryRouter>));
  await act(async () => { await new Promise((r) => setTimeout(r, 0)); });
};

describe('P3 purchases', () => {
  it('the purchase order list links the other purchase screens, and the PO number opens the order', async () => {
    await show(<PurchaseOrdersPage />);
    expect(box.querySelector('a[href="/purchases/direct"]')!.textContent).toBe('+ Direct purchase');
    expect(box.querySelector('a[href="/supplier-documents"]')).not.toBeNull();
    expect(box.querySelector('a[href="/purchase-orders/po2"]')!.textContent).toBe('PO-002');
  });

  it('direct purchase: three boxes, an empty item list that says what to do, and the purchase order warning', async () => {
    await show(<DirectPurchasePage />);
    expect(Array.from(box.querySelectorAll('section.ui-panel')).map((s) => s.getAttribute('aria-label'))).toEqual(['Supplier bill', 'Items', 'Bill amounts']);
    expect(box.textContent).toContain('No items yet.');
    expect(box.querySelector('[data-testid="dp-totals"]')).toBeNull();
    expect(box.querySelector('[data-testid="dp-po-note"]')!.textContent).toContain('receive it on that purchase order');
    expect((box.querySelector('#dp-freight') as HTMLInputElement)).not.toBeNull();
  });

  it('supplier documents: the purchase order warning and how each bill was read in plain words', async () => {
    await show(<SupplierDocumentsPage />);
    expect(box.querySelector('[data-testid="sd-po-note"]')!.textContent).toContain('post the bill from its goods receipt');
    expect(box.textContent).toContain('PDF text');
    expect(box.textContent).toContain('Photo (OCR)');
    expect(box.querySelector('[data-testid="sd-counts"] button[aria-pressed="false"]')).not.toBeNull();
  });
});
