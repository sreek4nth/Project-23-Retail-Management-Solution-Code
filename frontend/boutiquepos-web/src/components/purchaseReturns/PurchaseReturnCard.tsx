// src/components/purchaseReturns/PurchaseReturnCard.tsx
// C4 final run, G-04 — minimal purchase-return workflow on a goods receipt
// (maintainer decision 09 Dec 2026). Owner/Manager only; each return needs a
// manager/owner approval (email + PIN, ADR-003 Purpose = PurchaseReturn).
// Shows, per receipt line, what was received, already returned and can still be
// returned; posts a return; lists the returns already posted. Stock movement and
// the supplier credit are posted by the backend; no cash moves here.

import { useCallback, useEffect, useState, type FormEvent } from 'react';
import { purchaseReturnService } from '../../services/purchaseReturns/purchaseReturnService';
import { getPurchaseReturnError } from '../../services/purchaseReturns/purchaseReturnValidator';
import type { PurchaseReturnsForReceipt } from '../../types/purchaseReturn';

const newKey = () =>
  typeof crypto !== 'undefined' && 'randomUUID' in crypto
    ? crypto.randomUUID()
    : `${Date.now()}-${Math.random().toString(36).slice(2)}`;

const today = () => new Date().toISOString().slice(0, 10);
const currency = (n: number) => `₹${n.toLocaleString('en-IN', { minimumFractionDigits: 2 })}`;

const card: React.CSSProperties = {
  background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)',
  padding: '20px 24px', marginBottom: '20px',
};
const cardTitle: React.CSSProperties = {
  fontSize: '13px', fontWeight: 600, color: 'var(--rs-primary)',
  textTransform: 'uppercase', letterSpacing: '0.05em', marginBottom: '16px',
};
const th: React.CSSProperties = {
  padding: '8px 12px', textAlign: 'left', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-600)',
  textTransform: 'uppercase', letterSpacing: '0.05em', borderBottom: '1px solid var(--rs-neutral-300)',
};
const td: React.CSSProperties = { padding: '8px 12px', fontSize: '13px', color: 'var(--rs-neutral-900)' };
const input: React.CSSProperties = {
  padding: '6px 8px', borderRadius: 'var(--rs-radius)', border: '1px solid var(--rs-neutral-300)',
  fontSize: '13px', color: 'var(--rs-neutral-900)', background: 'var(--rs-white)', boxSizing: 'border-box',
};

interface Props {
  goodsReceiptId: string;
}

export default function PurchaseReturnCard({ goodsReceiptId }: Props) {
  const [data, setData] = useState<PurchaseReturnsForReceipt | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);

  const [open, setOpen] = useState(false);
  const [quantities, setQuantities] = useState<Record<string, string>>({});
  const [returnDate, setReturnDate] = useState(today());
  const [reason, setReason] = useState('');
  const [managerEmail, setManagerEmail] = useState('');
  const [pin, setPin] = useState('');
  const [formError, setFormError] = useState<string | null>(null);
  const [success, setSuccess] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);
  // One key per return attempt: a retried click replays instead of returning twice.
  const [idempotencyKey, setIdempotencyKey] = useState(newKey);

  const load = useCallback(() => {
    purchaseReturnService.getForReceipt(goodsReceiptId)
      .then(d => {
        if (!d || !Array.isArray(d.lines) || !Array.isArray(d.returns)) {
          setLoadError('Purchase returns are not available from the server.');
          return;
        }
        setData(d);
        setLoadError(null);
      })
      .catch(() => setLoadError('Could not load purchase returns.'));
  }, [goodsReceiptId]);

  useEffect(() => { load(); }, [load]);

  const resetForm = () => {
    setQuantities({}); setReason(''); setManagerEmail(''); setPin('');
    setReturnDate(today()); setFormError(null);
  };

  const handleSubmit = async (e: FormEvent) => {
    e.preventDefault();
    if (!data) return;
    setSuccess(null);
    const error = getPurchaseReturnError(data.lines, { quantities, reason, managerEmail, pin });
    if (error) { setFormError(error); return; }

    const lines = data.lines
      .map(l => ({ l, qty: Number((quantities[l.goodsReceiptLineItemId] ?? '').trim() || 0) }))
      .filter(x => x.qty > 0)
      .map((x, i) => ({
        lineNumber: i + 1,
        productVariantId: x.l.productVariantId,
        goodsReceiptLineItemId: x.l.goodsReceiptLineItemId,
        returnedQuantity: x.qty,
      }));

    setSubmitting(true);
    setFormError(null);
    try {
      const result = await purchaseReturnService.post({
        supplierId: data.supplierId,
        goodsReceiptId: data.goodsReceiptId,
        returnDate,
        reason: reason.trim(),
        managerEmail: managerEmail.trim(),
        pin,
        lines,
      }, idempotencyKey);
      setSuccess(
        `Return ${result.returnNumber} posted: ${result.totalQuantity} unit(s), ` +
        `${currency(result.totalCostValue)} credited to the supplier account.`
      );
      setIdempotencyKey(newKey());
      resetForm();
      setOpen(false);
      load();
    } catch (err: any) {
      setFormError(err?.response?.data?.error ?? 'Could not post the purchase return.');
    } finally {
      setSubmitting(false);
    }
  };

  if (loadError) return <div style={card}><p style={cardTitle}>Purchase Returns</p>
    <p style={{ fontSize: '13px', color: 'var(--rs-danger)', margin: 0 }}>{loadError}</p></div>;
  if (!data) return null;

  const anyEligible = data.lines.some(l => l.eligibleQuantity > 0);

  return (
    <div style={card} data-testid="purchase-return-card">
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
        <p style={{ ...cardTitle, marginBottom: 0 }}>Purchase Returns</p>
        {!open && anyEligible && (
          <button
            onClick={() => { setOpen(true); setSuccess(null); }}
            data-testid="open-purchase-return"
            style={{ padding: '6px 14px', border: '1px solid var(--rs-primary)', borderRadius: 'var(--rs-radius)', background: 'var(--rs-white)', color: 'var(--rs-primary)', fontSize: '13px', fontWeight: 600, cursor: 'pointer' }}
          >
            ↩ Return to Supplier
          </button>
        )}
      </div>

      {success && (
        <p data-testid="purchase-return-success" style={{ fontSize: '13px', color: 'var(--rs-success, #1a7f37)', margin: '12px 0 0' }}>{success}</p>
      )}

      {open && (
        <form onSubmit={handleSubmit} style={{ marginTop: '16px' }}>
          <table style={{ width: '100%', borderCollapse: 'collapse', marginBottom: '12px' }}>
            <thead>
              <tr>{['SKU', 'Received', 'Returned', 'Can Return', 'In Stock', 'Unit Cost', 'Return Qty'].map(h => <th key={h} style={th}>{h}</th>)}</tr>
            </thead>
            <tbody>
              {data.lines.map(l => (
                <tr key={l.goodsReceiptLineItemId} style={{ borderBottom: '1px solid var(--rs-neutral-300)' }}>
                  <td style={{ ...td, fontFamily: 'monospace' }}>{l.sku}</td>
                  <td style={td}>{l.receivedQuantity}</td>
                  <td style={td}>{l.returnedQuantity}</td>
                  <td style={td}>{l.eligibleQuantity}</td>
                  <td style={td}>{l.quantityOnHand}</td>
                  <td style={td}>{currency(l.unitCost)}</td>
                  <td style={td}>
                    <input
                      type="number" min="0" step="1" style={{ ...input, width: '80px' }}
                      disabled={l.eligibleQuantity <= 0}
                      value={quantities[l.goodsReceiptLineItemId] ?? ''}
                      onChange={e => setQuantities(q => ({ ...q, [l.goodsReceiptLineItemId]: e.target.value }))}
                      data-testid={`return-qty-${l.sku}`}
                    />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>

          <div style={{ display: 'grid', gridTemplateColumns: '1fr 2fr', gap: '10px', marginBottom: '10px' }}>
            <label style={{ fontSize: '12px', color: 'var(--rs-neutral-600)' }}>Return date
              <input type="date" style={{ ...input, width: '100%' }} value={returnDate} onChange={e => setReturnDate(e.target.value)} />
            </label>
            <label style={{ fontSize: '12px', color: 'var(--rs-neutral-600)' }}>Reason
              <input type="text" style={{ ...input, width: '100%' }} value={reason} onChange={e => setReason(e.target.value)}
                placeholder="e.g. Damaged in transit" data-testid="return-reason" />
            </label>
            <label style={{ fontSize: '12px', color: 'var(--rs-neutral-600)' }}>Approving manager / owner email
              <input type="email" style={{ ...input, width: '100%' }} value={managerEmail} onChange={e => setManagerEmail(e.target.value)} data-testid="return-manager-email" />
            </label>
            <label style={{ fontSize: '12px', color: 'var(--rs-neutral-600)' }}>PIN
              <input type="password" style={{ ...input, width: '100%' }} value={pin} onChange={e => setPin(e.target.value)} data-testid="return-pin" />
            </label>
          </div>

          <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', margin: '0 0 10px' }}>
            Stock is reduced now and the supplier account is credited at the receipt cost. No cash is paid out here.
          </p>

          {formError && (
            <p data-testid="purchase-return-error" style={{ fontSize: '13px', color: 'var(--rs-danger)', margin: '0 0 10px' }}>{formError}</p>
          )}

          <div style={{ display: 'flex', gap: '8px' }}>
            <button type="submit" disabled={submitting} data-testid="purchase-return-submit"
              style={{ padding: '8px 16px', border: 'none', borderRadius: 'var(--rs-radius)', background: 'var(--rs-primary)', color: 'var(--rs-white)', fontSize: '14px', fontWeight: 600, cursor: submitting ? 'wait' : 'pointer' }}>
              {submitting ? 'Posting…' : 'Post Return'}
            </button>
            <button type="button" onClick={() => { resetForm(); setOpen(false); }}
              style={{ padding: '8px 16px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', background: 'var(--rs-white)', fontSize: '14px', cursor: 'pointer' }}>
              Cancel
            </button>
          </div>
        </form>
      )}

      <div style={{ marginTop: '16px' }}>
        {data.returns.length === 0 ? (
          <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: 0 }}>No returns against this receipt.</p>
        ) : (
          <table style={{ width: '100%', borderCollapse: 'collapse' }} data-testid="purchase-return-list">
            <thead>
              <tr>{['Return', 'Date', 'Items', 'Qty', 'Credit', 'Reason'].map(h => <th key={h} style={th}>{h}</th>)}</tr>
            </thead>
            <tbody>
              {data.returns.map(r => (
                <tr key={r.purchaseReturnId} style={{ borderBottom: '1px solid var(--rs-neutral-300)' }}>
                  <td style={{ ...td, fontFamily: 'monospace' }}>{r.returnNumber}</td>
                  <td style={td}>{r.returnDate}</td>
                  <td style={td}>{r.lines.map(x => `${x.sku} × ${x.returnedQuantity}`).join(', ')}</td>
                  <td style={td}>{r.totalQuantity}</td>
                  <td style={td}>{currency(r.totalCostValue)}</td>
                  <td style={td}>{r.reason}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>
    </div>
  );
}
