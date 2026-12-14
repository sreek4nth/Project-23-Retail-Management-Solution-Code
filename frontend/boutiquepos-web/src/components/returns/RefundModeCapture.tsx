// src/components/returns/RefundModeCapture.tsx
// Phase 5 — Captures refund mode, amount, and optional reference number.

import type { RefundMode } from '../../types/returns';

interface Props {
  refundMode: RefundMode | '';
  onRefundModeChange: (mode: RefundMode) => void;
  refundAmount: number;
  maxRefundAmount: number;
  onRefundAmountChange: (amount: number) => void;
  referenceNumber: string;
  onReferenceNumberChange: (ref: string) => void;
  onSubmit: () => void;
  submitting: boolean;
  /**
   * C4: when true the amount is fixed by the server (the reserved, tax- and
   * discount-allocated entitlement of the returned lines) and cannot be edited.
   */
  amountLocked?: boolean;
}

function formatMoney(n: number) {
  return `₹${n.toLocaleString('en-IN', { minimumFractionDigits: 2 })}`;
}

const MODES: { value: RefundMode; label: string; description: string }[] = [
  { value: 'Cash',        label: 'Cash',        description: 'Hand cash to customer' },
  { value: 'UPI',         label: 'UPI',         description: 'Transfer via UPI — requires reference number' },
  { value: 'StoreCredit', label: 'Store Credit', description: 'Issue credit note for future purchases' },
];

export default function RefundModeCapture({
  refundMode, onRefundModeChange,
  refundAmount, maxRefundAmount, onRefundAmountChange,
  referenceNumber, onReferenceNumberChange,
  onSubmit, submitting,
  amountLocked = false,
}: Props) {
  const upiSelected = refundMode === 'UPI';
  const canSubmit   =
    refundMode !== '' &&
    refundAmount > 0 &&
    refundAmount <= maxRefundAmount &&
    (!upiSelected || referenceNumber.trim().length > 0) &&
    !submitting;

  const fieldStyle: React.CSSProperties = {
    width: '100%', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)',
    padding: '10px 12px', fontSize: '13px', color: 'var(--rs-neutral-900)',
    outline: 'none', boxSizing: 'border-box',
  };

  return (
    <div style={{
      background: 'var(--rs-white)', borderRadius: 'var(--rs-radius)', border: '1px solid var(--rs-neutral-300)',
      padding: '24px', display: 'flex', flexDirection: 'column', gap: '20px',
    }}>
      <div>
        <h2 style={{ margin: 0, fontSize: '15px', fontWeight: 700, color: 'var(--rs-neutral-900)' }}>Record Refund</h2>
        <p style={{ margin: '4px 0 0', fontSize: '12px', color: 'var(--rs-neutral-600)' }}>
          Maximum refundable: <span style={{ fontWeight: 600, color: 'var(--rs-primary)' }}>{formatMoney(maxRefundAmount)}</span>
        </p>
      </div>

      {/* Refund mode */}
      <div style={{ display: 'flex', flexDirection: 'column', gap: '8px' }}>
        <p style={{ margin: 0, fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-600)' }}>Refund method</p>
        {MODES.map(m => {
          const active = refundMode === m.value;
          return (
            <label
              key={m.value}
              style={{
                display: 'flex', alignItems: 'flex-start', gap: '12px', padding: '12px',
                borderRadius: 'var(--rs-radius)', border: `1px solid ${active ? 'var(--rs-primary)' : 'var(--rs-neutral-300)'}`,
                background: active ? 'var(--rs-primary-tint)' : 'var(--rs-white)', cursor: 'pointer',
              }}
            >
              <input
                type="radio"
                name="refundMode"
                value={m.value}
                checked={active}
                onChange={() => onRefundModeChange(m.value)}
                style={{ marginTop: '2px', accentColor: 'var(--rs-primary)' }}
              />
              <div>
                <p style={{ margin: 0, fontSize: '13px', fontWeight: 600, color: 'var(--rs-neutral-900)' }}>{m.label}</p>
                <p style={{ margin: '2px 0 0', fontSize: '12px', color: 'var(--rs-neutral-600)' }}>{m.description}</p>
              </div>
            </label>
          );
        })}
      </div>

      {/* Refund amount */}
      {amountLocked ? (
        <div>
          <p style={{ margin: '0 0 4px', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-600)' }}>Refund amount</p>
          <p style={{ margin: 0, fontSize: '18px', fontWeight: 700, color: 'var(--rs-primary)' }}>{formatMoney(refundAmount)}</p>
          <p style={{ margin: '4px 0 0', fontSize: '12px', color: 'var(--rs-neutral-600)' }}>
            Fixed by the original bill (discounts and GST as charged). It cannot be changed here.
          </p>
        </div>
      ) : (
        <div>
          <label style={{ display: 'block', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-600)', marginBottom: '6px' }}>
            Refund amount <span style={{ color: 'var(--rs-danger)' }}>*</span>
          </label>
          <div style={{ position: 'relative' }}>
            <span style={{ position: 'absolute', left: '12px', top: '50%', transform: 'translateY(-50%)', color: 'var(--rs-neutral-600)', fontSize: '13px' }}>₹</span>
            <input
              type="number"
              value={refundAmount || ''}
              min={0}
              max={maxRefundAmount}
              step={0.01}
              onChange={e => onRefundAmountChange(Number(e.target.value))}
              placeholder="0.00"
              style={{ ...fieldStyle, paddingLeft: '28px' }}
            />
          </div>
          {refundAmount > maxRefundAmount && (
            <p style={{ fontSize: '12px', color: 'var(--rs-danger)', marginTop: '4px' }}>
              Amount exceeds maximum refundable ({formatMoney(maxRefundAmount)}).
            </p>
          )}
        </div>
      )}

      {/* UPI reference number */}
      {upiSelected && (
        <div>
          <label style={{ display: 'block', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-600)', marginBottom: '6px' }}>
            UPI reference number <span style={{ color: 'var(--rs-danger)' }}>*</span>
          </label>
          <input
            type="text"
            value={referenceNumber}
            onChange={e => onReferenceNumberChange(e.target.value)}
            maxLength={200}
            placeholder="e.g. 401234567890"
            style={fieldStyle}
          />
        </div>
      )}

      <button
        onClick={onSubmit}
        disabled={!canSubmit}
        style={{
          width: '100%', padding: '12px', borderRadius: 'var(--rs-radius)', border: 'none',
          background: canSubmit ? 'var(--rs-success)' : 'var(--rs-neutral-300)',
          color: 'var(--rs-white)', fontSize: '14px', fontWeight: 700,
          cursor: canSubmit ? 'pointer' : 'not-allowed',
        }}
      >
        {submitting ? 'Recording…' : 'Record Refund'}
      </button>
    </div>
  );
}