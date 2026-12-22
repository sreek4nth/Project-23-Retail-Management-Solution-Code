// src/components/customers/CollectCustomerPaymentModal.tsx
// C4 Step 2 — customer debt collection UI. Posts /api/collections via
// customerService.recordCollection. Mirrors the styling/UX conventions of
// components/billing/ManagerApprovalDialog.tsx so this reads as part of the
// same app, not a bolted-on screen.
//
// Duplicate-request protection: an idempotency key is generated once when the
// modal opens and reused across retries of the SAME submit attempt (e.g. the
// network drops the response after the server already recorded it). A fresh
// key is only generated the next time the modal is opened for a new attempt.

import { useEffect, useState, type FormEvent } from 'react';
import OpenDuesPicker, { picksProblem, type DuePick, type OpenItem } from './OpenDuesPicker';
import type { OpenDue } from '../../types/customer';
import { useShop } from '../../shop/ShopContext';
import { customerService } from '../../services/customer/customerService';
import type { CollectionPaymentMode, RecordCollectionResult } from '../../types/customer';

interface CollectCustomerPaymentModalProps {
  customerId: string;
  customerName: string;
  onCollected: (result: RecordCollectionResult) => void;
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

export default function CollectCustomerPaymentModal({
  customerId,
  customerName,
  onCollected,
  onCancel,
}: CollectCustomerPaymentModalProps) {
  const [amount, setAmount] = useState('');
  const [paymentMode, setPaymentMode] = useState<CollectionPaymentMode>('Cash');
  const [referenceNumber, setReferenceNumber] = useState('');
  const [notes, setNotes] = useState('');
  const [submitting, setSubmitting] = useState(false);
  const { currentShop } = useShop();
  const [error, setError] = useState<string | null>(null);
  // W4 slice 2: open dues of these books, and which ones this money pays.
  const [dues, setDues] = useState<OpenItem[]>([]);
  const [dueMode, setDueMode] = useState<'oldest' | 'choose'>('oldest');
  const [picks, setPicks] = useState<DuePick>({});
  useEffect(() => {
    let alive = true;
    customerService.getOpenDues(customerId)
      .then(r => { if (alive) setDues(r.data.filter((d: OpenDue) => !currentShop || d.legalEntityId === currentShop.legalEntityId)
        .map((d: OpenDue) => ({ id: d.customerLedgerId, reference: d.reference, postedAt: d.postedAt, ageDays: d.ageDays, open: d.open }))); })
      .catch(() => { if (alive) setDues([]); });
    return () => { alive = false; };
  }, [customerId, currentShop?.legalEntityId]);   // eslint-disable-line react-hooks/exhaustive-deps

  // One key per modal lifetime (per attempt), not per keystroke/render.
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
    if (dueMode === 'choose') {
      const problem = picksProblem(dues, picks, parsedAmount);
      if (problem) { setError(problem); return; }
    }
    setError(null);
    setSubmitting(true);
    try {
      const res = await customerService.recordCollection({
        customerId,
        amount: parsedAmount,
        paymentMode,
        referenceNumber: referenceNumber.trim() || undefined,
        notes: notes.trim() || undefined,
        idempotencyKey,
        shopId: currentShop?.shopId,
        allocations: dueMode === 'choose'
          ? Object.entries(picks).map(([customerLedgerId, v]) => ({ customerLedgerId, amount: Number(v) }))
          : undefined,
      });
      onCollected(res.data);
    } catch (err: any) {
      const msg = err?.response?.data?.error ?? 'Could not record the collection.';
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
        aria-labelledby="collect-payment-title"
        data-testid="collect-customer-payment-dialog"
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
          id="collect-payment-title"
          style={{ fontSize: '16px', fontWeight: 600, color: 'var(--rs-neutral-900)', margin: 0 }}
        >
          Collect Payment — {customerName}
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
            data-testid="collection-amount-input"
            style={inputStyle}
          />
        </div>

        <div>
          <label style={labelStyle}>Payment mode</label>
          <select
            value={paymentMode}
            onChange={(e) => setPaymentMode(e.target.value as CollectionPaymentMode)}
            data-testid="collection-payment-mode"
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
            value={referenceNumber}
            onChange={(e) => setReferenceNumber(e.target.value)}
            placeholder="UPI txn id, cheque no., etc."
            data-testid="collection-reference-input"
            style={inputStyle}
          />
        </div>

        <OpenDuesPicker dues={dues} mode={dueMode} picks={picks} onMode={setDueMode} onPicks={setPicks} received={amountValid ? parsedAmount : undefined} />

        <div>
          <label style={labelStyle}>Notes (optional)</label>
          <input
            type="text"
            value={notes}
            onChange={(e) => setNotes(e.target.value)}
            data-testid="collection-notes-input"
            style={inputStyle}
          />
        </div>

        {error && (
          <div
            data-testid="collect-payment-error"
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
            data-testid="collect-payment-cancel"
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
            data-testid="collect-payment-confirm"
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
            {submitting ? 'Recording...' : 'Collect'}
          </button>
        </div>
      </form>
    </div>
  );
}
