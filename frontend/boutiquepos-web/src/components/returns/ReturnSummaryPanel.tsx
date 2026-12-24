// src/components/returns/ReturnSummaryPanel.tsx
// Phase 5 — Read-only summary of the return being processed.

import type { ReturnableItem, ReturnItemInput, ReturnQuote } from '../../types/returns';
import { lineRefund } from './returnRefund';

interface Props {
  invoiceNumber: string;
  saleDate: string;
  customerName?: string;
  originalTotal: number;
  items: ReturnableItem[];
  selected: ReturnItemInput[];
  returnReason: string;
  onReasonChange: (reason: string) => void;
  notes: string;
  onNotesChange: (notes: string) => void;
  onSubmit: () => void;
  submitting: boolean;
  /** C4: exact server quote for the current selection, when loaded. */
  quote?: ReturnQuote | null;
  submitLabel?: string;
}

function formatMoney(n: number) {
  return `₹${n.toLocaleString('en-IN', { minimumFractionDigits: 2 })}`;
}

const RETURN_REASONS = [
  'Wrong size',
  'Wrong colour',
  'Defective / damaged product',
  'Customer changed mind',
  'Duplicate purchase',
  'Quality not as expected',
  'Other',
];

const rowStyle: React.CSSProperties = { display: 'flex', justifyContent: 'space-between' };
const labelStyle: React.CSSProperties = { color: 'var(--rs-neutral-600)' };

export default function ReturnSummaryPanel({
  invoiceNumber, saleDate, customerName, originalTotal,
  items, selected, returnReason, onReasonChange,
  notes, onNotesChange, onSubmit, submitting, submitLabel = 'Process Return',
  quote,
}: Props) {
  const totalRefund = quote
    ? quote.totalRefundable
    : selected.reduce((sum, s) => {
        const item = items.find(i => i.saleItemId === s.saleItemId);
        return sum + (item ? lineRefund(item, s.returnQuantity) : 0);
      }, 0);

  const canSubmit = selected.length > 0 && returnReason.trim().length > 0 && !submitting;

  const fieldStyle: React.CSSProperties = {
    width: '100%', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)',
    padding: '10px 12px', fontSize: '13px', color: 'var(--rs-neutral-900)',
    background: 'var(--rs-white)', outline: 'none', boxSizing: 'border-box',
  };

  return (
    <div style={{
      background: 'var(--rs-white)', borderRadius: 'var(--rs-radius)', border: '1px solid var(--rs-neutral-300)',
      padding: '24px', display: 'flex', flexDirection: 'column', gap: '20px',
    }}>
      <h2 style={{ margin: 0, fontSize: '15px', fontWeight: 700, color: 'var(--rs-neutral-900)' }}>
        Return Summary
      </h2>

      {/* Invoice meta */}
      <div style={{ background: 'var(--rs-neutral-100)', borderRadius: 'var(--rs-radius)', padding: '12px 16px', fontSize: '13px', display: 'flex', flexDirection: 'column', gap: '6px' }}>
        <div style={rowStyle}>
          <span style={labelStyle}>Invoice</span>
          <span style={{ fontWeight: 600, color: 'var(--rs-neutral-900)' }}>{invoiceNumber}</span>
        </div>
        <div style={rowStyle}>
          <span style={labelStyle}>Sale date</span>
          <span style={{ color: 'var(--rs-neutral-900)' }}>{new Date(saleDate).toLocaleDateString('en-IN')}</span>
        </div>
        {customerName && (
          <div style={rowStyle}>
            <span style={labelStyle}>Customer</span>
            <span style={{ color: 'var(--rs-neutral-900)' }}>{customerName}</span>
          </div>
        )}
        <div style={rowStyle}>
          <span style={labelStyle}>Original total</span>
          <span style={{ color: 'var(--rs-neutral-900)' }}>{formatMoney(originalTotal)}</span>
        </div>
      </div>

      {/* Selected items summary */}
      {selected.length > 0 ? (
        <div style={{ display: 'flex', flexDirection: 'column', gap: '8px' }}>
          {selected.map(s => {
            const item = items.find(i => i.saleItemId === s.saleItemId)!;
            return (
              <div key={s.saleItemId} style={{ ...rowStyle, fontSize: '13px' }}>
                <span style={{ color: 'var(--rs-neutral-900)', whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis' }}>
                  {item.productName}
                  {item.size  && <span style={{ color: 'var(--rs-neutral-600)', marginLeft: '4px' }}>/ {item.size}</span>}
                  {item.color && <span style={{ color: 'var(--rs-neutral-600)', marginLeft: '4px' }}>/ {item.color}</span>}
                  <span style={{ color: 'var(--rs-neutral-600)', marginLeft: '4px' }}>× {s.returnQuantity}</span>
                </span>
                <span style={{ fontWeight: 600, color: 'var(--rs-neutral-900)', flexShrink: 0, marginLeft: '16px' }}>
                  {formatMoney(lineRefund(item, s.returnQuantity, quote))}
                </span>
              </div>
            );
          })}
          <div style={{ ...rowStyle, borderTop: '1px solid var(--rs-neutral-300)', paddingTop: '8px', fontWeight: 700, fontSize: '13px' }}>
            <span style={{ color: 'var(--rs-neutral-900)' }}>{quote && (quote.duesLowered ?? 0) > 0 ? 'Value of goods returned' : 'Refundable amount'}</span>
            <span style={{ color: 'var(--rs-primary)', fontSize: '16px' }}>{formatMoney(totalRefund)}</span>
          </div>
          {/* W5.1-0c (F-47): on a bill still owed on, the return lowers the dues first; only the rest is money back. */}
          {quote && (quote.duesLowered ?? 0) > 0 && (
            <div data-testid="return-dues-lowered" style={{ fontSize: '13px', display: 'flex', flexDirection: 'column', gap: '4px', marginTop: '6px' }}>
              <div style={rowStyle}>
                <span style={labelStyle}>Lowers the dues on this bill</span>
                <span style={{ color: 'var(--rs-neutral-900)' }}>{formatMoney(quote.duesLowered ?? 0)}</span>
              </div>
              <div style={rowStyle}>
                <span style={labelStyle}>Money to pay back</span>
                <span style={{ fontWeight: 600, color: 'var(--rs-neutral-900)' }}>{formatMoney(quote.moneyRefundable ?? 0)}</span>
              </div>
            </div>
          )}
        </div>
      ) : (
        <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', textAlign: 'center', padding: '8px 0', margin: 0 }}>
          No items selected yet.
        </p>
      )}

      {/* Return reason */}
      <div>
        <label style={{ display: 'block', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-600)', marginBottom: '6px' }}>
          Return reason <span style={{ color: 'var(--rs-danger)' }}>*</span>
        </label>
        <select
          value={returnReason}
          onChange={e => onReasonChange(e.target.value)}
          style={fieldStyle}
        >
          <option value="">Select a reason…</option>
          {RETURN_REASONS.map(r => (
            <option key={r} value={r}>{r}</option>
          ))}
        </select>
      </div>

      {/* Notes */}
      <div>
        <label style={{ display: 'block', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-600)', marginBottom: '6px' }}>
          Notes (optional)
        </label>
        <textarea
          value={notes}
          onChange={e => onNotesChange(e.target.value)}
          rows={2}
          maxLength={1000}
          placeholder="Any additional notes about this return…"
          style={{ ...fieldStyle, resize: 'none' }}
        />
      </div>

      {/* Submit */}
      <button
        onClick={onSubmit}
        disabled={!canSubmit}
        style={{
          width: '100%', padding: '12px', borderRadius: 'var(--rs-radius)', border: 'none',
          background: canSubmit ? 'var(--rs-primary)' : 'var(--rs-neutral-300)',
          color: 'var(--rs-white)', fontSize: '14px', fontWeight: 700,
          cursor: canSubmit ? 'pointer' : 'not-allowed',
        }}
      >
        {submitting ? 'Processing…' : submitLabel}
      </button>
    </div>
  );
}