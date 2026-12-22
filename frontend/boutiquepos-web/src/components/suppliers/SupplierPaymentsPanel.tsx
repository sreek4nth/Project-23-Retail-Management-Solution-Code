// W4 slice 3 (NR-17; W4-02; G-19): payments made to a supplier, the bills each one paid, and reversing a
// UPI/card payment once (owner or manager, with a reason). A cash payment is not reversed here: the money left
// the drawer, so a cash correction is a cash movement. The server checks every rule again.
import { useCallback, useEffect, useState } from 'react';
import { supplierService } from '../../services/supplier/supplierService';
import type { SupplierPaymentItem } from '../../types/supplier';
import { getApiError } from '../../api/apiError';

const fmt = (n: number) => '₹' + n.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });

// W4 slice 9a (manual check F-03): space between columns, so "Amount" and "Bills paid" do not run together.
const cell = { padding: '4px 10px 4px 0' };

export default function SupplierPaymentsPanel({ supplierId, reloadKey = '', onReversed }: { supplierId: string; reloadKey?: string; onReversed?: () => void }) {
  const [items, setItems] = useState<SupplierPaymentItem[] | null>(null);
  const [error, setError] = useState('');
  const [reversing, setReversing] = useState<string | null>(null);
  const [reason, setReason] = useState('');
  const [busy, setBusy] = useState(false);
  const [done, setDone] = useState('');

  const load = useCallback(async () => {
    setError('');
    try { setItems(await supplierService.getPayments(supplierId)); }
    catch (err) { setError(getApiError(err, 'Could not load the payments.').message); setItems([]); }
  }, [supplierId]);
  useEffect(() => { void load(); }, [load, reloadKey]);

  const reverse = async (id: string) => {
    if (reason.trim().length < 3) { setError('Give the reason for the reversal.'); return; }
    setBusy(true);
    try {
      await supplierService.reversePayment(id, reason.trim());
      const p = items?.find(i => i.supplierPaymentId === id);
      setReversing(null); setReason('');
      setDone(p ? `Payment of ${fmt(p.amount)}${p.reference ? ` (${p.reference})` : ''} reversed. It is kept in the list as Reversed.` : 'Payment reversed.');
      onReversed?.();
      await load();
    } catch (err) {
      setError(getApiError(err, 'Could not reverse the payment.').message);
    } finally { setBusy(false); }
  };

  if (items === null) return null;
  return (
    <section data-testid="supplier-payments" style={{ marginTop: '24px' }}>
      <h3 style={{ fontSize: '15px', margin: '0 0 8px 0' }}>Payments</h3>
      {error && <p role="alert" style={{ color: 'var(--rs-danger)', fontSize: '13px' }}>{error}</p>}
      {done && <p role="status" data-testid="supplier-payment-reversed" style={{ color: 'var(--rs-success, #1f7a4d)', fontSize: '13px' }}>{done}</p>}
      {items.length === 0 ? <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)' }}>No payments yet.</p> : (
        <table style={{ width: '100%', fontSize: '13px', borderCollapse: 'collapse' }}>
          <thead>
            <tr style={{ textAlign: 'left', color: 'var(--rs-neutral-600)' }}>
              <th style={cell}>Date</th><th style={cell}>Mode</th><th style={cell}>Reference</th><th style={{ ...cell, textAlign: 'right' }}>Amount</th><th style={cell}>Bills paid</th><th style={cell}>Status</th><th />
            </tr>
          </thead>
          <tbody>
            {items.map(p => (
              <tr key={p.supplierPaymentId} data-testid={`payment-${p.reference ?? p.supplierPaymentId}`} style={{ borderTop: '1px solid var(--rs-neutral-200)' }}>
                <td style={cell}>{p.paymentDate}</td>
                <td style={cell}>{p.paymentMode}</td>
                <td style={cell}>{p.reference ?? '—'}</td>
                <td style={{ ...cell, textAlign: 'right' }}>{fmt(p.amount)}</td>
                <td style={cell}>{p.bills.length === 0 ? '(before bill matching)' : p.bills.map(b => `${b.billNumber} ${fmt(b.amount)}`).join(', ')}</td>
                <td style={cell}>{p.reversedAt ? <span title={p.reversalReason ?? ''}>Reversed</span> : 'Posted'}</td>
                <td style={cell}>
                  {!p.reversedAt && p.paymentMode !== 'Cash' && (reversing === p.supplierPaymentId ? (
                    <span style={{ display: 'inline-flex', gap: '6px' }}>
                      <input aria-label="Reason for reversal" value={reason} onChange={e => setReason(e.target.value)} placeholder="Reason" style={{ width: '160px' }} />
                      <button type="button" disabled={busy} onClick={() => void reverse(p.supplierPaymentId)}>Confirm reversal</button>
                      <button type="button" disabled={busy} onClick={() => { setReversing(null); setReason(''); }}>Cancel</button>
                    </span>
                  ) : (
                    <button type="button" onClick={() => { setReversing(p.supplierPaymentId); setError(''); setDone(''); }}>Reverse</button>
                  ))}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </section>
  );
}
