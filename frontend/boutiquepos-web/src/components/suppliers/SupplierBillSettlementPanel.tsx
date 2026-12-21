// W3 slice 4 (NR-12, NR-17; check W3-02): settlement of one supplier bill - the bill as posted (it never
// changes), its frozen terms, a later cash discount (once) and its reversal (once), and the ledger rows.
import { useCallback, useEffect, useState } from 'react';
import { supplierBillService } from '../../services/supplierBills/supplierBillService';
import type { SupplierBillSettlement } from '../../types/supplierBill';

const money = (n: number) => `₹${n.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`;
const cell: React.CSSProperties = { padding: '6px 10px', fontSize: '13px', borderBottom: '1px solid var(--rs-neutral-300)', textAlign: 'left' };
const input: React.CSSProperties = { padding: '6px 8px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', fontSize: '13px' };
const todayLocal = () => {
  const d = new Date();
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
};
const LABELS: Record<string, string> = {
  BillPosted: 'Bill posted', CashDiscount: 'Cash discount', CashDiscountReversal: 'Cash discount reversed', PurchaseReturnCredit: 'Purchase return',
};

export default function SupplierBillSettlementPanel({ supplierBillId }: { supplierBillId: string }) {
  const [data, setData] = useState<SupplierBillSettlement | null>(null);
  const [amount, setAmount] = useState('');
  const [date, setDate] = useState(todayLocal());
  const [reference, setReference] = useState('');
  const [reason, setReason] = useState('');
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);

  const load = useCallback(() => supplierBillService.getSettlement(supplierBillId)
    .then(setData).catch(() => setError('The settlement could not be loaded.')), [supplierBillId]);
  useEffect(() => { void load(); }, [load]);

  if (!data) return error ? <div role="alert" style={{ color: 'var(--rs-danger)' }}>{error}</div> : null;
  const active = data.cashDiscounts.find(d => d.status === 'Posted');

  const give = async () => {
    setError('');
    const value = Number(amount);
    if (!(value > 0) || Math.round(value * 100) !== value * 100) { setError('Enter the cash discount amount agreed with the supplier (2 decimals).'); return; }
    if (value > data.grandTotal) { setError('The cash discount cannot be more than the bill total.'); return; }
    setBusy(true);
    try {
      await supplierBillService.postCashDiscount(supplierBillId, { discountDate: date, amount: value, reference: reference.trim() || undefined });
      setAmount(''); setReference('');
      await load();
    } catch (err: any) {
      setError(err?.response?.data?.error ?? 'The cash discount could not be saved. If the connection dropped, press again: it will not count twice.');
    } finally { setBusy(false); }
  };

  const reverse = async (id: string) => {
    setError('');
    if (!reason.trim()) { setError('Give a reason for the reversal.'); return; }
    setBusy(true);
    try {
      await supplierBillService.reverseCashDiscount(id, reason.trim());
      setReason('');
      await load();
    } catch (err: any) {
      setError(err?.response?.data?.error ?? 'The reversal could not be saved. If the connection dropped, press again: it will not count twice.');
    } finally { setBusy(false); }
  };

  return (
    <section aria-label="Settlement" style={{ marginTop: '28px' }}>
      <h3 style={{ fontSize: '18px', fontWeight: 600, margin: '0 0 8px 0' }}>Settlement</h3>
      <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: '0 0 12px 0' }}>
        Bill total {money(data.grandTotal)} (never changes)
        {data.dueDate ? ` · due ${data.dueDate}` : ' · no credit terms recorded'}
        {data.termsCashDiscountPercent ? ` · cash discount ${data.termsCashDiscountPercent}% until ${data.cashDiscountUntil}` : ''}
        {' · '}<strong data-testid="net-owed">Owed now {money(data.netOwed)}</strong>
      </p>

      <table style={{ borderCollapse: 'collapse', width: '100%', marginBottom: '12px' }}>
        <thead><tr>{['When', 'Entry', 'Amount', 'Note'].map(h => <th key={h} style={{ ...cell, color: 'var(--rs-neutral-600)', fontSize: '12px' }}>{h}</th>)}</tr></thead>
        <tbody>
          {data.ledger.map((l, i) => (
            <tr key={i}>
              <td style={cell}>{new Date(l.occurredAt).toLocaleString('en-IN', { dateStyle: 'medium', timeStyle: 'short' })}</td>
              <td style={cell}>{LABELS[l.movementType] ?? l.movementType}</td>
              <td style={{ ...cell, textAlign: 'right' }}>{money(l.amountDelta)}</td>
              <td style={cell}>{l.reason}</td>
            </tr>
          ))}
        </tbody>
      </table>

      {error && <div role="alert" style={{ color: 'var(--rs-danger)', fontSize: '13px', marginBottom: '8px' }}>{error}</div>}

      {data.state === 'Posted' && !active && (
        <div style={{ display: 'flex', gap: '8px', flexWrap: 'wrap', alignItems: 'end' }}>
          <label style={{ fontSize: '13px' }}>Cash discount ₹<br /><input aria-label="Cash discount amount" type="number" min={0.01} step={0.01} value={amount} onChange={e => setAmount(e.target.value)} style={input} /></label>
          <label style={{ fontSize: '13px' }}>Date<br /><input aria-label="Cash discount date" type="date" max={todayLocal()} value={date} onChange={e => setDate(e.target.value)} style={input} /></label>
          <label style={{ fontSize: '13px' }}>Reference (credit note)<br /><input aria-label="Cash discount reference" maxLength={100} value={reference} onChange={e => setReference(e.target.value)} style={input} /></label>
          <button type="button" className="rms-button" disabled={busy} onClick={give}>Give cash discount</button>
        </div>
      )}
      {active && (
        <div style={{ display: 'flex', gap: '8px', flexWrap: 'wrap', alignItems: 'end' }}>
          <span style={{ fontSize: '13px' }}>
            Cash discount {money(active.amount)} on {active.discountDate}{active.withinTerms ? ' (within terms)' : ' (outside the agreed period)'}
          </span>
          <label style={{ fontSize: '13px' }}>Reason<br /><input aria-label="Reversal reason" maxLength={300} value={reason} onChange={e => setReason(e.target.value)} style={input} /></label>
          <button type="button" className="rms-button" disabled={busy} onClick={() => reverse(active.cashDiscountId)}>Reverse cash discount</button>
        </div>
      )}
      <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', marginTop: '8px' }}>
        The amount is as agreed with the supplier. How a cash discount is worked out and booked is a customer decision (DEC-04f); it does not change stock cost.
      </p>
    </section>
  );
}
