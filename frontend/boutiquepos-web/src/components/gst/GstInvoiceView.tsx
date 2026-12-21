// src/components/gst/GstInvoiceView.tsx
// Phase 7 — Module 7.3: GST-compliant invoice display.
// Shows full tax breakdown: CGST/SGST (intrastate) or IGST (interstate),
// HSN codes per line, taxable value, and grand total.

import type { GstInvoiceSummary } from '../../types/gst';
import { quantityLabel } from '../../services/billing/quantityLabel';

interface GstInvoiceViewProps {
  invoice: GstInvoiceSummary;
  onClose?: () => void;
  onPrint?: () => void;
  onReprint?: () => void;
  printMode?: boolean; // when true: hides buttons, optimised for print
}

const fmt = (n: number) => '₹' + n.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
const fmtPct = (n: number) => n % 1 === 0 ? `${n}%` : `${n.toFixed(2)}%`;

export default function GstInvoiceView({
  invoice,
  onClose,
  onPrint,
  onReprint,
  printMode = false,
}: GstInvoiceViewProps) {
  const isIntrastate = invoice.gstType === 'Intrastate';
  const isInterstate = invoice.gstType === 'Interstate';

  return (
    <div style={{ fontFamily: 'system-ui, sans-serif', fontSize: '13px', color: '#111827' }}>
      {/* Header */}
      <div style={{ textAlign: 'center', paddingBottom: '16px', borderBottom: '2px solid #111827', marginBottom: '16px' }}>
        <h2 style={{ margin: '0 0 4px 0', fontSize: '18px', fontWeight: 700 }}>
          {invoice.legalBusinessName}
        </h2>
        <p style={{ margin: '2px 0', fontSize: '12px', color: '#374151' }}>
          GSTIN: <strong>{invoice.supplierGstin}</strong>
        </p>
        <p style={{ margin: '6px 0 0 0', fontSize: '15px', fontWeight: 600, letterSpacing: '1px' }}>
          TAX INVOICE
        </p>
      </div>

      {/* Invoice meta */}
      <div style={{ display: 'flex', justifyContent: 'space-between', marginBottom: '16px', fontSize: '13px' }}>
        <div style={{ display: 'flex', flexDirection: 'column', gap: '4px' }}>
          <span><strong>Invoice No:</strong> {invoice.invoiceNumber}</span>
          <span><strong>Date:</strong> {new Date(invoice.invoiceDate).toLocaleDateString('en-IN', { day: '2-digit', month: 'short', year: 'numeric' })}</span>
        </div>
        <div style={{ display: 'flex', flexDirection: 'column', gap: '4px', textAlign: 'right' }}>
          <span><strong>Tax Type:</strong> {isIntrastate ? 'CGST + SGST' : isInterstate ? 'IGST' : 'Tax jurisdiction unavailable'}</span>
          {invoice.customerName && <span><strong>Customer:</strong> {invoice.customerName}</span>}
        </div>
      </div>

      {/* Line Items Table */}
      <div style={{ overflowX: 'auto', marginBottom: '16px' }}>
        <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '12px' }}>
          <thead>
            <tr style={{ background: '#f3f4f6', borderTop: '1px solid #d1d5db', borderBottom: '1px solid #d1d5db' }}>
              <th style={th('left')}>Item / HSN</th>
              <th style={th('center')}>Qty</th>
              <th style={th('right')}>Rate</th>
              <th style={th('right')}>Discount</th>
              <th style={th('right')}>Taxable</th>
              {isIntrastate ? (
                <>
                  <th style={th('center')}>CGST %</th>
                  <th style={th('right')}>CGST ₹</th>
                  <th style={th('center')}>SGST %</th>
                  <th style={th('right')}>SGST ₹</th>
                </>
              ) : isInterstate ? (
                <>
                  <th style={th('center')}>IGST %</th>
                  <th style={th('right')}>IGST ₹</th>
                </>
              ) : (
                <th style={th('right')}>GST ₹</th>
              )}
              <th style={th('right')}>Total</th>
            </tr>
          </thead>
          <tbody>
            {invoice.items.map((item, idx) => (
              <tr key={idx} style={{ borderBottom: '1px solid #f3f4f6' }}>
                <td style={td('left')}>
                  <span style={{ fontWeight: 500 }}>{item.productName}</span>
                  <br />
                  <span style={{ color: '#6b7280', fontSize: '11px' }}>
                    {item.sku}
                    {item.hsnCode ? ` · HSN: ${item.hsnCode}` : ''}
                  </span>
                </td>
                <td style={td('center')}>{quantityLabel(item)}</td>
                <td style={td('right')}>{fmt(item.unitPrice)}</td>
                <td style={td('right')}>
                  {item.lineDiscountAmount > 0 ? (
                    <span style={{ color: '#16a34a' }}>−{fmt(item.lineDiscountAmount)}</span>
                  ) : '—'}
                </td>
                <td style={td('right')}>{fmt(item.taxableAmount)}</td>
                {isIntrastate ? (
                  <>
                    <td style={td('center')}>{fmtPct(item.cgstRate)}</td>
                    <td style={td('right')}>{fmt(item.cgstAmount)}</td>
                    <td style={td('center')}>{fmtPct(item.sgstRate)}</td>
                    <td style={td('right')}>{fmt(item.sgstAmount)}</td>
                  </>
                ) : isInterstate ? (
                  <>
                    <td style={td('center')}>{fmtPct(item.igstRate)}</td>
                    <td style={td('right')}>{fmt(item.igstAmount)}</td>
                  </>
                ) : (
                  <td style={td('right')}>{fmt(item.totalGstAmount)}</td>
                )}
                <td style={{ ...td('right'), fontWeight: 600 }}>{fmt(item.lineTotal)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      {/* Totals */}
      <div style={{ display: 'flex', justifyContent: 'flex-end', marginBottom: '16px' }}>
        <div style={{ minWidth: '280px', fontSize: '13px' }}>
          <TotalRow label="Sub Total" value={fmt(invoice.subTotal)} />
          {invoice.itemDiscountTotal > 0 && (
            <TotalRow label="Item Discounts" value={`−${fmt(invoice.itemDiscountTotal)}`} valueColor="#16a34a" />
          )}
          {invoice.invoiceDiscountAmount > 0 && (
            <TotalRow label="Invoice Discount" value={`−${fmt(invoice.invoiceDiscountAmount)}`} valueColor="#16a34a" />
          )}
          <TotalRow label="Taxable Value" value={fmt(invoice.taxableTotal)} border />
          {isIntrastate ? (
            <>
              <TotalRow label="CGST" value={fmt(invoice.totalCgst)} />
              <TotalRow label="SGST" value={fmt(invoice.totalSgst)} />
            </>
          ) : isInterstate ? (
            <TotalRow label="IGST" value={fmt(invoice.totalIgst)} />
          ) : null}
          <TotalRow label="Total GST" value={fmt(invoice.totalGst)} border />
          <TotalRow label="Grand Total" value={fmt(invoice.grandTotal)} bold large />
        </div>
      </div>

      {/* GST Rate Summary table */}
      <GstRateSummary invoice={invoice} isIntrastate={isIntrastate} isInterstate={isInterstate} />

      {/* Payment */}
      <div style={{ marginBottom: '16px', borderTop: '1px solid #e5e7eb', paddingTop: '12px' }}>
        <p style={{ fontWeight: 600, margin: '0 0 6px 0', fontSize: '13px' }}>Payment</p>
        {invoice.payments.map((p, i) => (
          <div key={i} style={{ display: 'flex', justifyContent: 'space-between', fontSize: '13px', marginBottom: '2px' }}>
            <span style={{ color: '#374151' }}>{p.paymentMode}</span>
            <span>{fmt(p.amount)}</span>
          </div>
        ))}
      </div>

      {/* Action buttons — hidden in print mode */}
      {!printMode && (
        <div style={{ display: 'flex', gap: '10px', justifyContent: 'flex-end', borderTop: '1px solid #e5e7eb', paddingTop: '16px' }}>
          {onPrint && (
            <button onClick={onPrint} style={actionBtn('#4f46e5')}>
              🖨️ Print Receipt
            </button>
          )}
          {onReprint && (
            <button onClick={onReprint} style={actionBtn('#6b7280', true)}>
              🔄 Reprint
            </button>
          )}
          {onClose && (
            <button onClick={onClose} style={actionBtn('#6b7280', true)}>
              Close
            </button>
          )}
        </div>
      )}
    </div>
  );
}

// ── GST Rate-wise summary (required for GST invoice compliance) ───────────────
function GstRateSummary({
  invoice,
  isIntrastate,
  isInterstate,
}: {
  invoice: GstInvoiceSummary;
  isIntrastate: boolean;
  isInterstate: boolean;
}) {
  const rateMap = new Map<number, { taxable: number; cgst: number; sgst: number; igst: number; totalGst: number }>();
  for (const item of invoice.items) {
    const r = item.gstRatePercent;
    const existing = rateMap.get(r) ?? { taxable: 0, cgst: 0, sgst: 0, igst: 0, totalGst: 0 };
    rateMap.set(r, {
      taxable: existing.taxable + item.taxableAmount,
      cgst: existing.cgst + item.cgstAmount,
      sgst: existing.sgst + item.sgstAmount,
      igst: existing.igst + item.igstAmount,
      totalGst: existing.totalGst + item.totalGstAmount,
    });
  }

  const rows = [...rateMap.entries()].sort((a, b) => a[0] - b[0]);

  return (
    <div style={{ marginBottom: '16px', padding: '10px 0', borderTop: '1px solid #e5e7eb' }}>
      <p style={{ fontWeight: 600, margin: '0 0 8px 0', fontSize: '12px', color: '#374151' }}>
        GST Summary by Rate
      </p>
      <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '12px' }}>
        <thead>
          <tr style={{ background: '#f9fafb' }}>
            <th style={th('left')}>GST Rate</th>
            <th style={th('right')}>Taxable Value</th>
            {isIntrastate ? (
              <>
                <th style={th('right')}>CGST</th>
                <th style={th('right')}>SGST</th>
              </>
            ) : isInterstate ? (
              <th style={th('right')}>IGST</th>
            ) : null}
            <th style={th('right')}>Total Tax</th>
          </tr>
        </thead>
        <tbody>
          {rows.map(([rate, vals]) => (
            <tr key={rate} style={{ borderBottom: '1px solid #f3f4f6' }}>
              <td style={td('left')}>{rate}%</td>
              <td style={td('right')}>₹{vals.taxable.toFixed(2)}</td>
              {isIntrastate ? (
                <>
                  <td style={td('right')}>₹{vals.cgst.toFixed(2)}</td>
                  <td style={td('right')}>₹{vals.sgst.toFixed(2)}</td>
                </>
              ) : isInterstate ? (
                <td style={td('right')}>₹{vals.igst.toFixed(2)}</td>
              ) : null}
              <td style={{ ...td('right'), fontWeight: 600 }}>
                ₹{(isIntrastate ? vals.cgst + vals.sgst : isInterstate ? vals.igst : vals.totalGst).toFixed(2)}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
// ── Helpers ───────────────────────────────────────────────────────────────────

function th(align: 'left' | 'center' | 'right'): React.CSSProperties {
  return { padding: '8px 10px', textAlign: align, fontWeight: 600, color: '#374151', fontSize: '11px', whiteSpace: 'nowrap' };
}

function td(align: 'left' | 'center' | 'right'): React.CSSProperties {
  return { padding: '8px 10px', textAlign: align, verticalAlign: 'top' };
}

function TotalRow({ label, value, valueColor, border, bold, large }: {
  label: string; value: string; valueColor?: string;
  border?: boolean; bold?: boolean; large?: boolean;
}) {
  return (
    <div style={{
      display: 'flex',
      justifyContent: 'space-between',
      padding: '4px 0',
      borderTop: border ? '1px solid #d1d5db' : undefined,
      marginTop: border ? '4px' : undefined,
      fontWeight: bold ? 700 : 400,
      fontSize: large ? '15px' : '13px',
    }}>
      <span style={{ color: '#374151' }}>{label}</span>
      <span style={{ color: valueColor ?? (bold ? '#111827' : undefined) }}>{value}</span>
    </div>
  );
}

function actionBtn(color: string, outline = false): React.CSSProperties {
  return {
    padding: '8px 16px',
    background: outline ? 'white' : color,
    color: outline ? color : 'white',
    border: `1px solid ${color}`,
    borderRadius: '8px',
    fontSize: '13px',
    fontWeight: 500,
    cursor: 'pointer',
  };
}