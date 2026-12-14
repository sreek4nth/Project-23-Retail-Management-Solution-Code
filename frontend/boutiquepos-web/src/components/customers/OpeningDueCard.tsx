// src/components/customers/OpeningDueCard.tsx
// C4 final run — G-01 (maintainer decision 09 Dec 2026): record an approved
// customer opening receivable (amount, balance-as-of date, reference, reason),
// one active per customer; correction = manager-approved reversal (PIN + reason),
// then record the right amount. Posts only to the customer ledger — no sale,
// tax or cash. Shown as "Unaged" in Customer Balances.

import { useCallback, useEffect, useState, type FormEvent } from 'react';
import { openingBalanceService, type OpeningDueEntry } from '../../services/customer/openingBalanceService';

const inr = (v: number) =>
  new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR', maximumFractionDigits: 2 }).format(v);
const when = (d?: string) =>
  d ? new Date(d).toLocaleString('en-IN', { day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' }) : '—';
const today = () => new Date().toISOString().slice(0, 10);

const input: React.CSSProperties = {
  width: '100%', padding: '8px 12px', borderRadius: 'var(--rs-radius)', border: '1px solid var(--rs-neutral-300)',
  fontSize: '14px', color: 'var(--rs-neutral-900)', background: 'var(--rs-white)', boxSizing: 'border-box',
};
const label: React.CSSProperties = { display: 'block', fontSize: '13px', fontWeight: 500, marginBottom: '4px', color: 'var(--rs-neutral-900)' };
const errBox: React.CSSProperties = {
  background: 'var(--rs-danger-bg)', border: '1px solid var(--rs-danger)', color: 'var(--rs-danger)',
  padding: '10px 14px', borderRadius: 'var(--rs-radius)', fontSize: '13px',
};
const btn = (primary: boolean, danger = false): React.CSSProperties => ({
  padding: '8px 14px', fontSize: '13px', borderRadius: 'var(--rs-radius)', cursor: 'pointer',
  border: primary ? 'none' : `1px solid ${danger ? 'var(--rs-danger)' : 'var(--rs-neutral-300)'}`,
  background: primary ? (danger ? 'var(--rs-danger)' : 'var(--rs-primary)') : 'var(--rs-white)',
  color: primary ? 'var(--rs-white)' : danger ? 'var(--rs-danger)' : 'var(--rs-neutral-900)',
});

function ReverseDialog({ customerId, entry, onDone, onCancel }: {
  customerId: string; entry: OpeningDueEntry; onDone: () => void; onCancel: () => void;
}) {
  const [email, setEmail] = useState('');
  const [pin, setPin] = useState('');
  const [reason, setReason] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setError(null); setBusy(true);
    try {
      await openingBalanceService.reverse(customerId, entry.ledgerId, { managerEmail: email.trim(), pin: pin.trim(), reason: reason.trim() });
      onDone();
    } catch (err: any) {
      setError(err?.response?.data?.error ?? 'Could not reverse the opening due.');
    } finally { setBusy(false); }
  };

  return (
    <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.4)', display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 1000 }}>
      <form onSubmit={submit} role="dialog" data-testid="opening-due-reverse-dialog"
        style={{ background: 'var(--rs-white)', borderRadius: 'var(--rs-radius)', padding: '24px', width: '100%', maxWidth: '440px', display: 'flex', flexDirection: 'column', gap: '14px', boxShadow: '0 20px 60px rgba(0,0,0,0.2)' }}>
        <h3 style={{ margin: 0, fontSize: '16px', fontWeight: 600 }}>Reverse opening due {inr(entry.amount)}</h3>
        <p style={{ margin: 0, fontSize: '13px', color: 'var(--rs-neutral-600)' }}>
          Manager approval required. A compensating entry is written; the original record is kept.
        </p>
        <div><label style={label}>Manager email</label>
          <input type="email" required autoComplete="off" value={email} onChange={e => setEmail(e.target.value)} style={input} data-testid="opening-due-reverse-email" /></div>
        <div><label style={label}>Manager PIN</label>
          <input type="password" inputMode="numeric" pattern="\d{4,6}" maxLength={6} required autoComplete="off" value={pin}
            onChange={e => setPin(e.target.value.replace(/\D/g, ''))} style={{ ...input, fontFamily: 'monospace', letterSpacing: '0.15em' }} data-testid="opening-due-reverse-pin" /></div>
        <div><label style={label}>Reason</label>
          <input type="text" required maxLength={200} value={reason} onChange={e => setReason(e.target.value)} style={input} data-testid="opening-due-reverse-reason" /></div>
        {error && <div style={errBox} data-testid="opening-due-reverse-error">{error}</div>}
        <div style={{ display: 'flex', gap: '10px', justifyContent: 'flex-end' }}>
          <button type="button" onClick={onCancel} disabled={busy} style={btn(false)}>Cancel</button>
          <button type="submit" disabled={busy || !reason.trim()} style={btn(true, true)} data-testid="opening-due-reverse-confirm">{busy ? 'Reversing...' : 'Reverse'}</button>
        </div>
      </form>
    </div>
  );
}

export default function OpeningDueCard({ customerId, onChanged, refreshKey = 0 }: { customerId: string; onChanged?: () => void; refreshKey?: number }) {
  const [entries, setEntries] = useState<OpeningDueEntry[]>([]);
  const [loadError, setLoadError] = useState('');
  const [amount, setAmount] = useState('');
  const [asOf, setAsOf] = useState(today());
  const [reference, setReference] = useState('');
  const [reason, setReason] = useState('');
  const [busy, setBusy] = useState(false);
  const [formError, setFormError] = useState<string | null>(null);
  const [reversing, setReversing] = useState<OpeningDueEntry | null>(null);

  const load = useCallback(async () => {
    setLoadError('');
    try {
      const data = await openingBalanceService.list(customerId);
      // Unknown API GET routes fall back to index.html (Program.cs MapFallbackToFile),
      // so an out-of-date backend answers 200 with HTML. Never render a non-list.
      if (Array.isArray(data)) setEntries(data);
      else { setEntries([]); setLoadError('Opening due is not available from the server. Restart the backend with the latest build.'); }
    }
    catch { setEntries([]); setLoadError('Failed to load opening due.'); }
  }, [customerId]);

  // refreshKey changes when collections change, so 'Collected against it' stays current.
  useEffect(() => { load(); }, [load, refreshKey]);

  const active = entries.find(e => !e.isReversed);
  const parsed = Number(amount);
  const amountValid = amount.trim() !== '' && Number.isFinite(parsed) && parsed > 0 && /^\d+(\.\d{1,2})?$/.test(amount.trim());

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    if (!amountValid) { setFormError('Enter an amount greater than zero (up to 2 decimals).'); return; }
    if (!reason.trim()) { setFormError('Reason is required.'); return; }
    setFormError(null); setBusy(true);
    try {
      await openingBalanceService.post(customerId, { amount: parsed, asOfDate: asOf, reference: reference.trim() || undefined, reason: reason.trim() });
      setAmount(''); setReference(''); setReason('');
      await load(); onChanged?.();
    } catch (err: any) {
      setFormError(err?.response?.data?.error ?? 'Could not record the opening due.');
    } finally { setBusy(false); }
  };

  return (
    <div style={{ marginBottom: '20px' }} data-testid="opening-due-card">
      <h2 style={{ fontSize: '15px', fontWeight: 700, color: 'var(--rs-neutral-900)', margin: '0 0 12px' }}>Opening Due</h2>
      <div style={{ background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: '18px 20px', display: 'flex', flexDirection: 'column', gap: '14px' }}>
        {loadError && <div style={errBox}>{loadError}</div>}

        {active ? (
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'flex-start', gap: '16px' }} data-testid="opening-due-active">
            <div style={{ fontSize: '13px', color: 'var(--rs-neutral-900)', display: 'flex', flexDirection: 'column', gap: '4px' }}>
              <div><strong style={{ fontSize: '18px' }}>{inr(active.amount)}</strong> owed as of <strong>{active.asOfDate}</strong> <span style={{ color: 'var(--rs-neutral-600)' }}>(unaged)</span></div>
              <div style={{ color: 'var(--rs-neutral-600)' }}>{active.notes}</div>
              <div style={{ color: 'var(--rs-neutral-600)' }}>Recorded {when(active.recordedAt)} by {active.recordedBy || '—'}</div>
              {active.appliedByCollections > 0 && (
                <div style={{ color: 'var(--rs-neutral-600)' }}>Collected against it so far: {inr(active.appliedByCollections)}</div>
              )}
            </div>
            <button onClick={() => setReversing(active)} style={btn(false, true)} data-testid="opening-due-reverse">Reverse</button>
          </div>
        ) : (
          <form onSubmit={submit} style={{ display: 'grid', gridTemplateColumns: '140px 150px 1fr', gap: '10px', alignItems: 'end' }}>
            <div><label style={label}>Amount (₹)</label>
              <input type="number" min="0.01" step="0.01" value={amount} onChange={e => setAmount(e.target.value)} style={input} data-testid="opening-due-amount" /></div>
            <div><label style={label}>Balance as of</label>
              <input type="date" max={today()} value={asOf} onChange={e => setAsOf(e.target.value)} required style={input} data-testid="opening-due-asof" /></div>
            <div><label style={label}>Reference (optional)</label>
              <input type="text" maxLength={100} value={reference} onChange={e => setReference(e.target.value)} placeholder="e.g. old ledger page" style={input} data-testid="opening-due-reference" /></div>
            <div style={{ gridColumn: '1 / 3' }}><label style={label}>Reason</label>
              <input type="text" maxLength={200} value={reason} onChange={e => setReason(e.target.value)} placeholder="Why this amount is owed" style={input} data-testid="opening-due-reason" /></div>
            <button type="submit" disabled={busy || !amountValid || !reason.trim()}
              style={{ ...btn(true), opacity: busy || !amountValid || !reason.trim() ? 0.6 : 1 }} data-testid="opening-due-record">
              {busy ? 'Recording...' : 'Record opening due'}
            </button>
          </form>
        )}
        {formError && <div style={errBox} data-testid="opening-due-error">{formError}</div>}

        {entries.some(e => e.isReversed) && (
          <div style={{ fontSize: '12px', color: 'var(--rs-neutral-600)' }}>
            <div style={{ fontWeight: 600, textTransform: 'uppercase', marginBottom: '6px' }}>Reversed opening dues</div>
            {entries.filter(e => e.isReversed).map(e => (
              <div key={e.ledgerId} style={{ padding: '4px 0', borderTop: '1px solid var(--rs-neutral-300)' }}>
                {inr(e.amount)} as of {e.asOfDate} — reversed {when(e.reversedAt)} by {e.reversedBy || '—'}. {e.reversalReason}
              </div>
            ))}
          </div>
        )}
      </div>

      {reversing && (
        <ReverseDialog customerId={customerId} entry={reversing}
          onCancel={() => setReversing(null)}
          onDone={() => { setReversing(null); load(); onChanged?.(); }} />
      )}
    </div>
  );
}
