// W2 slice 9 (NR-21; check W2-04): the A4 estimate and tax invoice show the saved issuer, lines,
// units, rates, tax and totals; a cancelled invoice is marked VOID; the estimate says it is not
// a tax invoice.
import { describe, it, expect, afterEach, beforeEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { EstimateDocument } from './EstimateDocumentPage';
import { InvoiceDocument } from './InvoiceDocumentPage';
import type { Estimate } from '../../types/estimates';
import type { GstInvoiceSummary } from '../../types/gst';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const estimate: Estimate = {
  estimateId: 'e1', estimateNumber: 'EST/26-27/0001', status: 'PartlyConverted', customerName: 'Demo customer',
  subTotal: 4800, taxableTotal: 4067.8, gstTotal: 732.2, grandTotal: 4800, version: 2, createdAt: '2026-12-21T10:00:00Z',
  sellerName: 'Demo Paints Pvt Ltd', sellerGstin: '29ABCDE1234F1Z5', shopLabel: 'S1 – Main shop',
  lines: [{ lineId: 'l1', lineNumber: 1, productVariantId: 'v1', productId: 'p1', productName: 'Interior emulsion', sku: 'EMU-WHT', hsnCode: '3209',
    quantity: 40, unitPrice: 120, enteredUnitCode: 'TIN', enteredUnitFactor: 20, enteredQuantity: 2, rateName: 'Dealer',
    gstRate: 18, taxInclusive: true, taxableAmount: 4067.8, gstAmount: 732.2, lineTotal: 4800 }],
};

const line = {
  productName: 'Paint brush 4 inch', sku: 'BRUSH-4', hsnCode: '9603', quantity: 2, unitPrice: 230, lineDiscountAmount: 0,
  taxableAmount: 389.83, gstRatePercent: 18, totalGstAmount: 70.17, cgstRate: 9, cgstAmount: 35.09, sgstRate: 9, sgstAmount: 35.08,
  igstRate: 0, igstAmount: 0, lineTotal: 460,
};
const invoice: GstInvoiceSummary = {
  saleId: 's1', invoiceNumber: 'INV/26-27/0012', invoiceDate: '2026-12-21', postedAt: '2026-12-21T10:30:00Z', gstType: null,
  supplierGstin: '29ABCDE1234F1Z5', legalBusinessName: 'Demo Paints Pvt Ltd', items: [line],
  subTotal: 460, itemDiscountTotal: 0, invoiceDiscountAmount: 0, taxableTotal: 389.83, totalCgst: 35.09, totalSgst: 35.08, totalIgst: 0,
  totalGst: 70.17, grandTotal: 460, payments: [{ paymentMode: 'UPI', amount: 460 }],
};

let root: Root;
let box: HTMLDivElement;
beforeEach(() => { box = document.createElement('div'); root = createRoot(box); });
afterEach(() => act(() => root.unmount()));

describe('A4 documents (W2 slice 9)', () => {
  it('estimate: issuer, unit quantity, rate name, total, status and "not a tax invoice"', async () => {
    await act(async () => { root.render(<EstimateDocument estimate={estimate} />); });
    expect(box.textContent).toContain('Demo Paints Pvt Ltd');
    expect(box.textContent).toContain('GSTIN: 29ABCDE1234F1Z5');
    expect(box.textContent).toContain('S1 – Main shop');
    const row = box.querySelector('[data-testid="doc-line-EMU-WHT"]')!.textContent;
    expect(row).toContain('2 TIN (40)');
    expect(row).toContain('Dealer');
    expect(box.querySelector('[data-testid="doc-total"]')!.textContent).toBe('₹4,800.00');
    expect(box.querySelector('[data-testid="doc-status"]')!.textContent).toBe('Status: Partly converted');
    expect(box.textContent).toContain('This is an estimate, not a tax invoice.');
  });

  it('invoice: CGST/SGST split, total and payment; a cancelled one is marked VOID', async () => {
    await act(async () => { root.render(<InvoiceDocument invoice={invoice} />); });
    expect(box.textContent).toContain('TAX INVOICE');
    expect(box.textContent).toContain('INV/26-27/0012');
    expect(box.querySelector('[data-testid="doc-line-BRUSH-4"]')!.textContent).toContain('9%');
    expect(box.querySelector('[data-testid="doc-total"]')!.textContent).toBe('₹460.00');
    expect(box.textContent).toContain('UPI ₹460.00');
    expect(box.querySelector('[data-testid="doc-void"]')).toBeNull();
    await act(async () => { root.render(<InvoiceDocument invoice={{ ...invoice, cancelledAt: '2026-12-22T09:00:00Z' }} />); });
    expect(box.querySelector('[data-testid="doc-void"]')!.textContent).toContain('VOID');
  });

  it('invoice: inter-state shows IGST instead of CGST/SGST', async () => {
    const igstLine = { ...line, cgstRate: 0, cgstAmount: 0, sgstRate: 0, sgstAmount: 0, igstRate: 18, igstAmount: 70.17 };
    await act(async () => {
      root.render(<InvoiceDocument invoice={{ ...invoice, items: [igstLine], totalCgst: 0, totalSgst: 0, totalIgst: 70.17 }} />);
    });
    expect(box.textContent).toContain('IGST');
    expect(box.textContent).not.toContain('CGST');
  });
});
