import { describe, it, expect } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import ThermalReceipt, { receiptTime } from './ThermalReceipt';
import type { GstInvoiceSummary } from '../../types/gst';

// W2 slice 1: GAP-W0-006 (receipt time) and GAP-W1-034 (no inherited product name on the receipt).
const invoice = (postedAt?: string): GstInvoiceSummary => ({
  saleId: 's1',
  invoiceNumber: 'INV/26-27/0001',
  invoiceDate: '2026-12-14',
  postedAt,
  gstType: 'Intrastate',
  supplierGstin: '32ABCDE1234F1Z5',
  legalBusinessName: 'Demo Paints',
  items: [],
  subTotal: 0,
  itemDiscountTotal: 0,
  invoiceDiscountAmount: 0,
  taxableTotal: 0,
  totalCgst: 0,
  totalSgst: 0,
  totalIgst: 0,
  totalGst: 0,
  grandTotal: 0,
  payments: [],
});

describe('ThermalReceipt', () => {
  it('shows the posting time in shop time (IST), not 05:30', () => {
    expect(receiptTime('2026-12-14T09:15:00Z')).toContain('02:45');
    const html = renderToStaticMarkup(<ThermalReceipt invoice={invoice('2026-12-14T09:15:00Z')} printType="Original" />);
    expect(html).toContain('02:45');
    expect(html).not.toContain('05:30');
  });

  it('shows no time when the posting time is unknown', () => {
    const html = renderToStaticMarkup(<ThermalReceipt invoice={invoice()} printType="Original" />);
    expect(html).not.toContain('Time:');
  });

  it('does not print the inherited product name', () => {
    const html = renderToStaticMarkup(<ThermalReceipt invoice={invoice('2026-12-14T09:15:00Z')} printType="Original" />);
    expect(html).not.toContain('BoutiquePOS');
    expect(html).toContain('Demo Paints');
  });
});
