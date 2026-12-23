// src/components/printing/ThermalReceipt.tsx
// Phase 7 — Module 7.4: 80mm thermal receipt layout for browser-based printing.
// No hardware SDK. Uses CSS @media print + window.print().
// This component renders in a dedicated /receipts/:saleId/print route
// with no surrounding navigation so the print dialog captures only the receipt.

import type { GstInvoiceSummary } from '../../types/gst';
import { quantityLabel } from '../../services/billing/quantityLabel';

interface ThermalReceiptProps {
  invoice: GstInvoiceSummary;
  printType: 'Original' | 'Reprint';
  // W5 slice 3 (W5-03): print profile and copy marks. Defaults keep the C4 receipt (80 mm, standard footer).
  width?: '80mm' | '58mm';
  footerText?: string;
  copyNumber?: number;
  testPrint?: boolean;
}

const fmt = (n: number) => '₹' + n.toFixed(2);

// W2 slice 1 (GAP-W0-006): the time comes from the posting timestamp, shown in shop time (IST).
// invoiceDate is a date only, so formatting it as a time always showed 05:30.
export const receiptTime = (postedAt?: string) =>
  postedAt
    ? new Date(postedAt).toLocaleTimeString('en-IN', { hour: '2-digit', minute: '2-digit', timeZone: 'Asia/Kolkata' })
    : '';
const dotline = '·'.repeat(32);

export default function ThermalReceipt({ invoice, printType, width = '80mm', footerText = '', copyNumber, testPrint = false }: ThermalReceiptProps) {
  const narrow = width === '58mm';
  const isIntrastate = invoice.gstType === 'Intrastate';
  const isInterstate = invoice.gstType === 'Interstate';

  return (
    <>
      {/* Print-specific CSS injected into the page head via style tag */}
      <style>{`
        @media print {
          @page {
            size: ${width} auto;
            margin: 4mm;
          }
          body {
            margin: 0;
            padding: 0;
          }
          .no-print {
            display: none !important;
          }
          .thermal-receipt {
            width: ${narrow ? '50mm' : '72mm'};
            font-size: 11px;
            font-family: 'Courier New', Courier, monospace;
            color: #000;
          }
        }
        .thermal-receipt {
          width: ${narrow ? '230px' : '320px'};
          font-family: 'Courier New', Courier, monospace;
          font-size: 12px;
          color: #111;
          line-height: 1.5;
          margin: 0 auto;
          padding: 8px 0;
        }
        .thermal-receipt .center  { text-align: center; }
        .thermal-receipt .right   { text-align: right; }
        .thermal-receipt .bold    { font-weight: bold; }
        .thermal-receipt .large   { font-size: 15px; }
        .thermal-receipt .small   { font-size: 10px; }
        .thermal-receipt .divider { border: none; border-top: 1px dashed #555; margin: 4px 0; }
        .thermal-receipt .row     { display: flex; justify-content: space-between; }
        .thermal-receipt .item-name { max-width: 200px; word-wrap: break-word; }
      `}</style>

      <div className="thermal-receipt">
        {/* Store Header */}
        <div className="center bold" style={{ fontSize: '14px', marginBottom: '2px' }}>
          {invoice.legalBusinessName}
        </div>
        <div className="center small">GSTIN: {invoice.supplierGstin}</div>
        <div className="center bold" style={{ margin: '4px 0', letterSpacing: '1px' }}>
          {testPrint ? 'TEST PRINT - NOT A BILL'
            : printType === 'Reprint' ? (copyNumber ? `*** REPRINT · COPY ${copyNumber} ***` : '*** REPRINT ***') : 'RECEIPT'}
        </div>
        {invoice.cancelledAt && (
          <div className="center bold" data-testid="receipt-void" style={{ margin: '4px 0', border: '2px solid #000', padding: '2px' }}>
            VOID - CANCELLED {new Date(invoice.cancelledAt).toLocaleDateString('en-IN')}
          </div>
        )}

        <hr className="divider" />

        {/* Invoice meta */}
        <div className="row small">
          <span>Invoice: {invoice.invoiceNumber}</span>
          <span>{new Date(invoice.invoiceDate).toLocaleDateString('en-IN')}</span>
        </div>
        <div className="row small">
          <span>{invoice.postedAt ? `Time: ${receiptTime(invoice.postedAt)}` : ''}</span>
          <span>Tax: {isIntrastate ? 'CGST+SGST' : isInterstate ? 'IGST' : 'Jurisdiction unavailable'}</span>
        </div>
        {invoice.customerName && (
          <div className="small">Customer: {invoice.customerName}</div>
        )}

        <hr className="divider" />

        {/* Line items */}
        {invoice.items.map((item, idx) => (
          <div key={idx} style={{ marginBottom: '6px' }}>
            <div className="item-name" style={{ fontWeight: 500 }}>
              {item.productName}
              {item.hsnCode ? ` [${item.hsnCode}]` : ''}
            </div>
            <div className="small" style={{ color: '#555' }}>{item.sku}</div>
            <div className="row">
              <span className="small">{quantityLabel(item)} × {fmt(item.unitPrice)}</span>
              <span>{fmt(item.lineTotal)}</span>
            </div>
            {item.lineDiscountAmount > 0 && (
              <div className="row small" style={{ color: '#555' }}>
                <span>  Discount</span>
                <span>-{fmt(item.lineDiscountAmount)}</span>
              </div>
            )}
            <div className="row small" style={{ color: '#555' }}>
              <span>  Taxable: {fmt(item.taxableAmount)}</span>
              {isIntrastate
                ? <span>CGST {item.cgstRate}% + SGST {item.sgstRate}%</span>
                : isInterstate
                  ? <span>IGST {item.igstRate}%</span>
                  : <span>GST {fmt(item.totalGstAmount)}</span>
              }
            </div>
          </div>
        ))}

        <hr className="divider" />

        {/* Bill summary */}
        <div className="row"><span>Sub Total</span><span>{fmt(invoice.subTotal)}</span></div>
        {invoice.itemDiscountTotal > 0 && (
          <div className="row"><span>Item Discount</span><span>-{fmt(invoice.itemDiscountTotal)}</span></div>
        )}
        {invoice.invoiceDiscountAmount > 0 && (
          <div className="row"><span>Invoice Discount</span><span>-{fmt(invoice.invoiceDiscountAmount)}</span></div>
        )}
        <div className="row"><span>Taxable Value</span><span>{fmt(invoice.taxableTotal)}</span></div>

        <hr className="divider" />

        {/* Tax breakdown */}
        {isIntrastate ? (
          <>
            <div className="row small"><span>CGST</span><span>{fmt(invoice.totalCgst)}</span></div>
            <div className="row small"><span>SGST</span><span>{fmt(invoice.totalSgst)}</span></div>
          </>
        ) : isInterstate ? (
          <div className="row small"><span>IGST</span><span>{fmt(invoice.totalIgst)}</span></div>
        ) : null}
        <div className="row small"><span>Total GST</span><span>{fmt(invoice.totalGst)}</span></div>

        <hr className="divider" />

        {/* Grand total */}
        <div className="row bold large" style={{ margin: '4px 0' }}>
          <span>GRAND TOTAL</span>
          <span>{fmt(invoice.grandTotal)}</span>
        </div>

        <hr className="divider" />

        {/* Payment modes */}
        {invoice.payments.map((p, i) => (
          <div key={i} className="row small">
            <span>{p.paymentMode}</span>
            <span>{fmt(p.amount)}</span>
          </div>
        ))}

        <hr className="divider" />

        {/* Footer */}
        {footerText.trim() ? (
          <div className="center small" data-testid="receipt-footer" style={{ marginTop: '8px', whiteSpace: 'pre-wrap' }}>{footerText}</div>
        ) : (
          <>
            <div className="center small" style={{ marginTop: '8px' }}>
              Thank you for shopping!
            </div>
            <div className="center small" style={{ color: '#555' }}>
              Goods once sold will not be returned
            </div>
          </>
        )}

        {/* Reprint watermark */}
        {printType === 'Reprint' && (
          <div className="center bold" style={{ margin: '8px 0', fontSize: '11px', border: '1px dashed #555', padding: '4px' }}>
            *** DUPLICATE COPY{copyNumber ? ` ${copyNumber}` : ''} ***
          </div>
        )}

        <div className="center small" style={{ color: '#aaa', marginTop: '8px' }}>
          {dotline}
        </div>
      </div>
    </>
  );
}