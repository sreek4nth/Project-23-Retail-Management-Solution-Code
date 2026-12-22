// src/components/suppliers/RecordSupplierPaymentModal.tsx
// C4 Step 2 — supplier payment posting UI. Posts /api/supplier-payments via
// supplierService.recordPayment. Styling mirrors
// components/billing/ManagerApprovalDialog.tsx for visual consistency.
//
// Note: a Cash payment is paid out of the poster's open shift on the backend
// (ShiftGuard.ResolveForPostingAsync). If no shift is open, the API returns a
// NoOpenShift error code, surfaced here as the plain error message.

import { useEffect, useState, type FormEvent } from 'react';
import OpenDuesPicker, { picksProblem, type DuePick, type OpenItem } from '../customers/OpenDuesPicker';
import { useShop } from '../../shop/ShopContext';
import { supplierService } from '../../services/supplier/supplierService';
import type { SupplierPaymentMode, RecordSupplierPaymentResult } from '../../types/supplier';

interface RecordSupplierPaymentModalProps {
  supplierId: string;
  supplierName: string;
  onRecorded: (result: RecordSupplierPaymentResult) => void;
  onCancel: () => void;
}

const inputStyle: React.CSSProperties = {
  width: '100%',
  padding: '8px 12px',
  borderRadius: 'var(--rs-radius)',
  border: '1px solid var(--rs-neutral-300)',
  fontSize: '14px',
  color: 'var(--rs-neutral-900)',
  background: 'var(--rs-white)',
  boxSizing: 'border-box',
};

const labelStyle: React.CSSProperties = {
  display: 'block',
  fontSize: '13px',
  fontWeight: 500,
  color: 'var(--rs-neutral-900)',
  marginBottom: '4px',
};

const today = () => new Date().toISOString().slice(0, 10);

export default function RecordSupplierPaymentModal({
  supplierId,
  supplierName,
  onRecorded,
  onCancel,
}: RecordSupplierPaymentModalProps) {
  const [amount, setAmount] = useState('');
  const [paymentDate, setPaymentDate] = useState(today());
  const [paymentMode, setPaymentMode] = useState<SupplierPaymentMode>('Cash');
  const [reference, setReference] = useState('');
  const [remarks, setRemarks] = useState('');
  const [submitting, setSubmitting] = useState(false);
  const { currentShop } = useShop();
  const [error, setError] = useState<string | null>(null);
  // W4 slice 3 (G-19): bills still open in these books; a payment can never be more than their total.
  const [bills, setBills] = useState<OpenItem[]>([]);
  const [owed, setOwed] = useState<number | null>(null);
  const [billMode, setBillMode] = useState<'oldest' | 'choose'>('oldest');
  const [picks, setPicks] = useState<DuePick>({});
  useEffect(() => {
    let alive = true;
    supplierService.getOpenBills(supplierId, currentShop?.shopId)
      .then(r => {
        if (!alive) return;
        setOwed(r.totalOpen);
        setBills(r.bills.map(b => ({ id: b.supplierBillId, reference: b.billNumber, postedAt: b.postedAt, ageDays: b.ageDays, open: b.open })));
      })
      .catch(() => { if (alive) { setOwed(null); setBills([]); } });
    return () => { alive = false; };
  }, [supplierId, currentShop?.shopId]);

  // G-11: one key per modal lifetime (one payment attempt). A retry from the same
  // dialog after a network failure reuses it, so the backend replays rather than
  // posting twice. A definite failure is rolled back server-side, so reusing the
  // key for a corrected retry is also safe.
  const [idempotencyKey] = useState(() =>
    typeof crypto !== 'undefined' && 'randomUUID' in crypto
      ? crypto.randomUUID()
      : `${Date.now()}-${Math.random().toString(36).slice(2)}`
  );

  const parsedAmount = Number(amount);
  const amountValid = amount.trim() !== '' && Number.isFinite(parsedAmount) && parsedAmount > 0;

  const handleSubmit = async (e: FormEvent) => {
    e.preventDefault();
    if (!amountValid) {
      setError('Enter a valid amount greater than zero.');
      return;
    }
    if (owed !== null && parsedAmount > owed) {
      setError(`₹${parsedAmount.toFixed(2)} is more than the ₹${owed.toFixed(2)} owed to this supplier in these books. A payment in advance needs a decision (DEC-07b).`);
      return;
    }
    if (billMode === 'choose') {
      const problem = picksProblem(bills, picks, parsedAmount);
      if (problem) { setError(problem); return; }
    }
    setError(null);
    setSubmitting(true);
    try {
      const result = await supplierService.recordPayment({
        supplierId,
        paymentDate,
        amount: parsedAmount,
        paymentMode,
        reference: reference.trim() || undefined,
        remarks: remarks.trim() || undefined,
        shopId: currentShop?.shopId,
        allocations: billMode === 'choose'
          ? Object.entries(picks).map(([supplierBillId, v]) => ({ supplierBillId, amount: Number(v) }))
          : undefined,
      }, idempotencyKey);
      onRecorded(result);
    } catch (err: any) {
      const msg = err?.response?.data?.error ?? 'Could not record the payment.';
      setError(msg);
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <div
      style={{
        position: 'fixed',
        inset: 0,
        background: 'rgba(0,0,0,0.4)',
        display: 'flex',
        alignItems: 'center',
        justifyContent: 'center',
        zIndex: 1000,
      }}
    >
      <form
        onSubmit={handleSubmit}
        role="dialog"
        aria-labelledby="record-supplier-payment-title"
        data-testid="record-supplier-payment-dialog"
        style={{
          background: 'var(--rs-white)',
          borderRadius: 'var(--rs-radius)',
          padding: '24px',
          width: '100%',
          maxWidth: '440px',
          boxShadow: '0 20px 60px rgba(0,0,0,0.2)',
          display: 'flex',
          flexDirection: 'column',
          gap: '16px',
        }}
      >
        <h3
          id="record-supplier-payment-title"
          style={{ fontSize: '16px', fontWeight: 600, color: 'var(--rs-neutral-900)', margin: 0 }}
        >
          Record Payment — {supplierName}
        </h3>

        {/* W4 slice 1: the books this money goes to (the open shift's shop, else the current shop). */}
        {currentShop && (
          <p data-testid="books-line" style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', margin: '-4px 0 0 0' }}>
            Books: {currentShop.legalEntityName} — {currentShop.code} {currentShop.name}
          </p>
        )}

        <div>
          <label style={labelStyle}>Amount (₹)</label>
          <input
            type="number"
            inputMode="decimal"
            min="0.01"
            step="0.01"
            value={amount}
            onChange={(e) => setAmount(e.target.value)}
            placeholder="0.00"
            required
            data-testid="supplier-payment-amount-input"
            style={inputStyle}
          />
        </div>

        <div>
          <label style={labelStyle}>Payment date</label>
          <input
            type="date"
            value={paymentDate}
            onChange={(e) => setPaymentDate(e.target.value)}
            required
            data-testid="supplier-payment-date-input"
            style={inputStyle}
          />
        </div>

        <div>
          <label style={labelStyle}>Payment mode</label>
          <select
            value={paymentMode}
            onChange={(e) => setPaymentMode(e.target.value as SupplierPaymentMode)}
            data-testid="supplier-payment-mode"
            style={inputStyle}
          >
            <option value="Cash">Cash</option>
            <option value="UPI">UPI</option>
            <option value="Card">Card</option>
          </select>
        </div>

        <div>
          <label style={labelStyle}>Reference (optional)</label>
          <input
            type="text"
            value={reference}
            onChange={(e) => setReference(e.target.value)}
            placeholder="UPI txn id, cheque no., etc."
            data-testid="supplier-payment-reference-input"
            style={inputStyle}
          />
        </div>

        {owed !== null && (
          <p data-testid="supplier-owed" style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', margin: 0 }}>
            Owed in these books: <strong>₹{owed.toLocaleString('en-IN', { minimumFractionDigits: 2 })}</strong>
          </p>
        )}
        <OpenDuesPicker dues={bills} noun={{ one: 'bill', many: 'bills' }} mode={billMode} picks={picks} onMode={setBillMode} onPicks={setPicks} received={amountValid ? parsedAmount : undefined} />

        <div>
          <label style={labelStyle}>Remarks (optional)</label>
          <input
            type="text"
            value={remarks}
            onChange={(e) => setRemarks(e.target.value)}
            data-testid="supplier-payment-remarks-input"
            style={inputStyle}
          />
        </div>

        {error && (
          <div
            data-testid="supplier-payment-error"
            style={{
              background: 'var(--rs-danger-bg)',
              border: '1px solid var(--rs-danger)',
              color: 'var(--rs-danger)',
              padding: '10px 14px',
              borderRadius: 'var(--rs-radius)',
              fontSize: '13px',
            }}
          >
            {error}
          </div>
        )}

        <div style={{ display: 'flex', gap: '12px', justifyContent: 'flex-end', paddingTop: '4px' }}>
          <button
            type="button"
            onClick={onCancel}
            disabled={submitting}
            data-testid="supplier-payment-cancel"
            style={{
              padding: '8px 16px',
              fontSize: '13px',
              border: '1px solid var(--rs-neutral-300)',
              borderRadius: 'var(--rs-radius)',
              color: 'var(--rs-neutral-900)',
              background: 'var(--rs-white)',
              cursor: submitting ? 'not-allowed' : 'pointer',
            }}
          >
            Cancel
          </button>
          <button
            type="submit"
            disabled={submitting || !amountValid}
            data-testid="supplier-payment-confirm"
            style={{
              padding: '8px 16px',
              fontSize: '13px',
              border: 'none',
              borderRadius: 'var(--rs-radius)',
              color: 'var(--rs-white)',
              background: 'var(--rs-primary)',
              cursor: submitting ? 'not-allowed' : 'pointer',
              opacity: submitting || !amountValid ? 0.6 : 1,
            }}
          >
            {submitting ? 'Recording...' : 'Record Payment'}
          </button>
        </div>
      </form>
    </div>
  );
}
