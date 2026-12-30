import { useState } from 'react';
import type { PaymentMode, PaymentSplitEntry } from '../../types/billing';
import { getReconciliationError, getCreditSaleError } from '../../services/billing/paymentValidator';

interface PaymentCapturePanelProps {
  grandTotal: number;
  splits: PaymentSplitEntry[];
  onChange: (splits: PaymentSplitEntry[]) => void;
  // C4 final run, G-02: owner/manager credit sale - payments may be less than the
  // total (or none); the rest goes on the customer's account.
  creditMode?: boolean;
  // Set by the page when the credit portion is refused (limit / customer), so the
  // panel does not also promise "will be added to the customer's account".
  creditBlocked?: boolean;
  // W4 slice 5 (ADM-11, CTL-03): the UPI ID the owner approved for this shop (setting payments.upi_payee_vpa).
  // Empty = nothing shown. Showing it does not verify a payment.
  upiPayee?: { vpa: string; name: string; qrDataUrl?: string | null } | null;
}

let nextId = 1;

const inputStyle: React.CSSProperties = {
  fontSize: '13px',
  padding: '4px 6px',
  borderRadius: 'var(--rs-radius)',
  border: '1px solid var(--rs-neutral-300)',
};

export default function PaymentCapturePanel({ grandTotal, splits, onChange, creditMode = false, creditBlocked = false, upiPayee = null }: PaymentCapturePanelProps) {
  const [newMode, setNewMode] = useState<PaymentMode>('Cash');

  const totalEntered = splits.reduce((sum, s) => sum + s.amount, 0);
  const remaining = Math.round((grandTotal - totalEntered) * 100) / 100;
  const error = creditMode ? getCreditSaleError(grandTotal, splits) : getReconciliationError(grandTotal, splits);

  const addSplit = () => {
    const amount = remaining > 0 ? remaining : 0;
    const base: PaymentSplitEntry = {
      id: String(nextId++),
      paymentMode: newMode,
      amount,
      referenceNumber: undefined,
    };
    // C3 DEC-04: for cash, default CashReceived to the applied amount
    if (newMode === 'Cash') {
      base.cashReceived = amount;
      base.cashApplied = amount;
      base.changeGiven = 0;
    }
    onChange([...splits, base]);
  };

  const updateSplit = (id: string, patch: Partial<PaymentSplitEntry>) => {
    onChange(splits.map((s) => (s.id === id ? { ...s, ...patch } : s)));
  };

  const removeSplit = (id: string) => {
    onChange(splits.filter((s) => s.id !== id));
  };

  // For cash mode, the applied amount cannot exceed the cash received.
  // When amount changes, we keep cashReceived >= amount by bumping cashReceived.
  const handleAmountChange = (split: PaymentSplitEntry, newAmount: number) => {
    if (split.paymentMode === 'Cash') {
      const received = split.cashReceived ?? 0;
      const adjustedReceived = received < newAmount ? newAmount : received;
      updateSplit(split.id, {
        amount: newAmount,
        cashApplied: newAmount,
        cashReceived: adjustedReceived,
        changeGiven: Math.round((adjustedReceived - newAmount) * 100) / 100,
      });
    } else {
      updateSplit(split.id, { amount: newAmount });
    }
  };

  const handleCashReceivedChange = (split: PaymentSplitEntry, received: number) => {
    const change = Math.max(0, Math.round((received - split.amount) * 100) / 100);
    updateSplit(split.id, {
      cashReceived: received,
      cashApplied: split.amount,
      changeGiven: change,
    });
  };

  return (
    <div style={{ borderTop: '1px solid var(--rs-neutral-300)', paddingTop: '12px', marginTop: '12px' }}>
      <h4 style={{ fontSize: '14px', fontWeight: 600, margin: '0 0 8px 0', color: 'var(--rs-neutral-900)' }}>
        Payment
      </h4>

      {splits.map((split) => {
        const change =
          split.paymentMode === 'Cash' && split.cashReceived != null
            ? Math.max(0, Math.round((split.cashReceived - split.amount) * 100) / 100)
            : null;

        return (
          <div
            key={split.id}
            style={{
              border: '1px solid var(--rs-neutral-300)',
              borderRadius: 'var(--rs-radius)',
              padding: '8px',
              marginBottom: '8px',
            }}
          >
            <div style={{ display: 'flex', alignItems: 'center', gap: '8px', marginBottom: '6px' }}>
              <select
                value={split.paymentMode}
                onChange={(e) => updateSplit(split.id, { paymentMode: e.target.value as PaymentMode })}
                style={inputStyle}
              >
                <option value="Cash">Cash</option>
                <option value="UPI">UPI</option>
                <option value="Card">Card</option>
              </select>

              <input
                type="number"
                min={0}
                value={split.amount}
                onChange={(e) => handleAmountChange(split, Number(e.target.value) || 0)}
                placeholder="Applied"
                style={{ ...inputStyle, width: '90px' }}
              />

              <span style={{ fontSize: '12px', color: 'var(--rs-neutral-600)' }}>applied</span>

              <button
                onClick={() => removeSplit(split.id)}
                style={{
                  marginLeft: 'auto',
                  background: 'none',
                  border: 'none',
                  color: 'var(--rs-danger)',
                  cursor: 'pointer',
                  fontSize: '13px',
                }}
              >
                Remove
              </button>
            </div>

            {split.paymentMode === 'Cash' ? (
              <div style={{ display: 'flex', alignItems: 'center', gap: '8px', marginBottom: '6px' }}>
                <span style={{ fontSize: '12px', color: 'var(--rs-neutral-600)' }}>Cash received:</span>
                <input
                  type="number"
                  min={split.amount}
                  value={split.cashReceived ?? ''}
                  onChange={(e) => handleCashReceivedChange(split, Number(e.target.value) || 0)}
                  data-testid={`cash-received-${split.id}`}
                  style={{ ...inputStyle, width: '90px' }}
                />
                {change != null && (
                  <span
                    style={{
                      fontSize: '12px',
                      fontWeight: 500,
                      color: change > 0 ? 'var(--rs-success)' : 'var(--rs-neutral-600)',
                    }}
                  >
                    Change: ₹{change.toFixed(2)}
                  </span>
                )}
              </div>
            ) : (
              <div style={{ display: 'flex', alignItems: 'center', gap: '8px', marginBottom: '6px', flexWrap: 'wrap' }}>
                <span style={{ fontSize: '12px', color: 'var(--rs-neutral-600)' }}>Reference no.:</span>
                <input
                  type="text"
                  placeholder="e.g. TXN-12345"
                  value={split.referenceNumber ?? ''}
                  onChange={(e) => updateSplit(split.id, { referenceNumber: e.target.value || undefined })}
                  style={{ ...inputStyle, flex: 1, minWidth: '120px' }}
                />
                <span style={{ fontSize: '12px', color: 'var(--rs-neutral-600)' }}>Operator:</span>
                <input
                  type="text"
                  placeholder="who verified"
                  value={split.operator ?? ''}
                  onChange={(e) => updateSplit(split.id, { operator: e.target.value || undefined })}
                  data-testid={`operator-${split.id}`}
                  style={{ ...inputStyle, width: '130px' }}
                />
              </div>
            )}

          </div>
        );
      })}

      {upiPayee && upiPayee.vpa && splits.some((s) => s.paymentMode === 'UPI') && (
        <div data-testid="upi-payee" className="ui-upi">
          {/* W5 slice 0 (W4 review 5.4): the shop's bank-issued QR picture, always with the UPI ID written next to it.
              P2 (productization): large enough to scan from the customer's phone, with the amount to pay by UPI. */}
          {upiPayee.qrDataUrl && (
            <img src={upiPayee.qrDataUrl} alt={`UPI QR for ${upiPayee.vpa}`} data-testid="upi-qr-image" />
          )}
          <div>
            <div className="ui-upi-amount">₹{splits.filter((s) => s.paymentMode === 'UPI').reduce((sum, s) => sum + s.amount, 0).toFixed(2)} by UPI</div>
            Pay by UPI to <strong>{upiPayee.vpa}</strong>{upiPayee.name ? ` (${upiPayee.name})` : ''}
            <br />
            <span className="rms-muted">
              Check that the money has arrived before you finish the bill. Recording UPI here is not a bank check; it is checked later against the statement.
            </span>
          </div>
        </div>
      )}

      <div style={{ display: 'flex', alignItems: 'center', gap: '8px', marginTop: '8px' }}>
        <select
          value={newMode}
          onChange={(e) => setNewMode(e.target.value as PaymentMode)}
          style={inputStyle}
        >
          <option value="Cash">Cash</option>
          <option value="UPI">UPI</option>
          <option value="Card">Card</option>
        </select>
        <button
          onClick={addSplit}
          style={{
            fontSize: '13px',
            padding: '4px 10px',
            borderRadius: 'var(--rs-radius)',
            border: '1px solid var(--rs-primary)',
            color: 'var(--rs-primary)',
            background: 'var(--rs-white)',
            cursor: 'pointer',
          }}
        >
          + Add payment
        </button>
      </div>

      <div style={{ marginTop: '12px', fontSize: '13px', display: 'flex', flexDirection: 'column', gap: '4px' }}>
        <Row label="Grand Total" value={grandTotal} />
        <Row label="Entered" value={totalEntered} />
        {creditMode && remaining > 0 ? (
          <Row label="On credit (customer account)" value={remaining} />
        ) : (
          <Row
            label={remaining >= 0 ? 'Remaining' : 'Overpaid'}
            value={Math.abs(remaining)}
            highlight={remaining !== 0}
          />
        )}
      </div>

      {error ? (
        <p style={{ fontSize: '12px', color: 'var(--rs-danger)', marginTop: '8px' }}>{error}</p>
      ) : creditMode && !creditBlocked ? (
        <p style={{ fontSize: '12px', color: 'var(--rs-primary)', marginTop: '8px' }} data-testid="credit-portion-note">
          ₹{remaining.toFixed(2)} will be added to the customer's account.
        </p>
      ) : splits.length > 0 ? (
        <p style={{ fontSize: '12px', color: 'var(--rs-success)', marginTop: '8px' }}>✓ Payment fully reconciled.</p>
      ) : null}
    </div>
  );
}

function Row({ label, value, highlight }: { label: string; value: number; highlight?: boolean }) {
  return (
    <div style={{ display: 'flex', justifyContent: 'space-between', fontWeight: highlight ? 600 : 400, color: 'var(--rs-neutral-900)' }}>
      <span>{label}</span>
      <span style={{ color: highlight ? 'var(--rs-danger)' : undefined }}>₹{value.toFixed(2)}</span>
    </div>
  );
}