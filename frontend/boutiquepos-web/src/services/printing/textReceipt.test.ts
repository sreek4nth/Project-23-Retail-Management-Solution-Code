// W5.1-2a (HW-07, HW-08): dot-matrix text receipt - fixed width, no rupee sign, copy and test marks.
import { describe, it, expect } from 'vitest';
import { leftRight, textColumns, textReceiptLines } from './textReceipt';
import type { GstInvoiceSummary } from '../../types/gst';

const invoice = {
  saleId: 's1', invoiceNumber: 'INV/26-27/0009', invoiceDate: '2026-12-24', postedAt: '2026-12-24T05:00:00Z', gstType: 'Intrastate',
  supplierGstin: '29ABCDE1234F1Z5', legalBusinessName: 'Synthetic Paints Private Limited, a very long synthetic business name',
  customerName: 'Synthetic contractor',
  items: [{ productName: 'Synthetic emulsion 20 L premium interior washable', sku: 'SYN-EM20', hsnCode: '3209', quantity: 2, unitPrice: 118,
    lineDiscountAmount: 0, taxableAmount: 200, gstRatePercent: 18, totalGstAmount: 36, cgstRate: 9, cgstAmount: 18, sgstRate: 9, sgstAmount: 18,
    igstRate: 0, igstAmount: 0, lineTotal: 236 }],
  subTotal: 236, itemDiscountTotal: 0, invoiceDiscountAmount: 0, taxableTotal: 200, totalCgst: 18, totalSgst: 18, totalIgst: 0, totalGst: 36,
  grandTotal: 236, payments: [{ paymentMode: 'UPI', amount: 236 }],
} as unknown as GstInvoiceSummary;

describe('text receipt (W5.1-2a)', () => {
  it('maps the paper setting; other widths keep the thermal receipt', () => {
    expect(textColumns('text-40')).toBe(40);
    expect(textColumns('text-80')).toBe(80);
    expect(textColumns('80mm')).toBeNull();
    expect(leftRight('Sub Total', 'Rs.236.00', 20)).toBe('Sub Total  Rs.236.00');
  });

  it('every line fits the width; totals on the right; no rupee sign', () => {
    for (const cols of [40, 80] as const) {
      const lines = textReceiptLines(invoice, cols, { printType: 'Original' });
      expect(Math.max(...lines.map((l) => l.length))).toBeLessThanOrEqual(cols);
      const total = lines.find((l) => l.startsWith('GRAND TOTAL'))!;
      expect(total.endsWith('Rs.236.00')).toBe(true);
      expect(lines.join('\n')).not.toContain('₹');
      expect(lines.join('\n')).toContain('CGST 9% + SGST 9%');
    }
  });

  it('marks reprints and test prints', () => {
    expect(textReceiptLines(invoice, 40, { printType: 'Reprint', copyNumber: 2 }).join('\n')).toContain('*** REPRINT - COPY 2 ***');
    expect(textReceiptLines(invoice, 40, { printType: 'Original', testPrint: true }).join('\n')).toContain('TEST PRINT - NOT A BILL');
  });
});
