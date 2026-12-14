// src/components/customers/CreditLimitCard.tsx
// C4 final run — G-03 (maintainer decision 09 Dec 2026): minimum owner/manager
// interface to enable and manage a customer's credit limit, reusing the existing
// backend (request -> manager PIN token -> approve, or reject). A customer can buy
// on credit only once an approved positive limit exists (ADR-004: the approved
// limit IS the enablement). The requester cannot approve their own request
// (backend four-eyes rule), so a second owner/manager approves with their PIN.

import { useCallback, useEffect, useState, type FormEvent } from 'react';
import { creditLimitService } from '../../services/customer/creditLimitService';
import type { CustomerCreditLimit, CreditCheckResult, CreditLimitHistoryEntry } from '../../types/creditLimit';

const inr = (v: number) =>
  new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR', maximumFractionDigits: 2 }).format(v);
const when = (d?: string) =>
  d ? new Date(d).toLocaleString('en-IN', { day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' }) : '—';

const input: React.CSSProperties = {
  width: '100%', padding: '8px 12px', borderRadius: 'var(--rs-radius)', border: '1px solid var(--rs-neutral-300)',
  fontSize: '14px', color: 'var(--rs-neutral-900)', background: 'var(--rs-white)', boxSizing: 'border-box',
};
const btn = (primary: boolean, danger = false): React.CSSProperties => ({
  padding: '6px 12px', fontSize: '12px', borderRadius: 'var(--rs-radius)', cursor: 'pointer',
  border: primary ? 'none' : `1px solid ${danger ? 'var(--rs-danger)' : 'var(--rs-neutral-300)'}`,
  background: primary ? 'var(--rs-primary)' : 'var(--rs-white)',
  color: primary ? 'var(--rs-white)' : danger ? 'var(--rs-danger)' : 'var(--rs-neutral-900)',
});
const errBox: React.CSSProperties = {
  background: 'var(--rs-danger-bg)', border: '1px solid var(--rs-danger)', color: 'var(--rs-danger)',
  padding: '10px 14px', borderRadius: 'var(--rs-radius)', fontSize: '13px',
};

function ApproveDialog({ entry, onDone, onCancel }: {
  entry: CreditLimitHistoryEntry; onDone: () => void; onCancel: () => void;
}) {
  const [email, setEmail] = useState('');
  const [pin, setPin] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setError(null); setBusy(true);
    try {
      await creditLimitService.approveWithPin(entry.id, entry.requestedAmount, email.trim(), pin.trim());
      onDone();
    } catch (err: any) {
      setError(err?.response?.data?.error ?? 'Could not approve this credit limit.');
    } finally { setBusy(false); }
  };

  return (
    <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.4)', display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 1000 }}>
      <form onSubmit={submit} role="dialog" data-testid="credit-limit-approve-dialog"
        style={{ background: 'var(--rs-white)', borderRadius: 'var(--rs-radius)', padding: '24px', width: '100%', maxWidth: '420px', display: 'flex', flexDirection: 'column', gap: '14px', boxShadow: '0 20px 60px rgba(0,0,0,0.2)' }}>
        <h3 style={{ margin: 0, fontSize: '16px', fontWeight: 600, color: 'var(--rs-neutral-900)' }}>Approve credit limit {inr(entry.requestedAmount)}</h3>
        <p style={{ margin: 0, fontSize: '13px', color: 'var(--rs-neutral-600)' }}>
          A manager or owner other than the person who requested it must approve with their PIN.
        </p>
        <div>
          <label style={{ display: 'block', fontSize: '13px', fontWeight: 500, marginBottom: '4px' }}>Approver email</label>
          <input type="email" required autoComplete="off" value={email} onChange={e => setEmail(e.target.value)} style={input} data-testid="credit-limit-approver-email" />
        </div>
        <div>
          <label style={{ display: 'block', fontSize: '13px', fontWeight: 500, marginBottom: '4px' }}>Approver PIN</label>
          <input type="password" inputMode="numeric" pattern="\d{4,6}" maxLength={6} required autoComplete="off" value={pin}
            onChange={e => setPin(e.target.value.replace(/\D/g, ''))} style={{ ...input, fontFamily: 'monospace', letterSpacing: '0.15em' }} data-testid="credit-limit-approver-pin" />
        </div>
        {error && <div style={errBox} data-testid="credit-limit-approve-error">{error}</div>}
        <div style={{ display: 'flex', gap: '10px', justifyContent: 'flex-end' }}>
          <button type="button" onClick={onCancel} disabled={busy} style={btn(false)}>Cancel</button>
          <button type="submit" disabled={busy} style={btn(true)} data-testid="credit-limit-approve-confirm">{busy ? 'Approving...' : 'Approve'}</button>
        </div>
      </form>
    </div>
  );
}

export default function CreditLimitCard({ customerId, refreshKey = 0 }: { customerId: string; refreshKey?: number }) {
  const [limit, setLimit] = useState<CustomerCreditLimit | null>(null);
  const [check, setCheck] = useState<CreditCheckResult | null>(null);
  const [loadError, setLoadError] = useState('');
  const [amount, setAmount] = useState('');
  const [notes, setNotes] = useState('');
  const [busy, setBusy] = useState(false);
  const [formError, setFormError] = useState<string | null>(null);
  const [approving, setApproving] = useState<CreditLimitHistoryEntry | null>(null);

  const load = useCallback(async () => {
    setLoadError('');
    try {
      const [l, c] = await Promise.all([
        creditLimitService.getForCustomer(customerId),
        creditLimitService.check(customerId, 0),
      ]);
      // Same guard as OpeningDueCard: an out-of-date backend can answer with HTML.
      if (!l || typeof l !== 'object' || !Array.isArray((l as any).history)) {
        setLoadError('Credit limit is not available from the server.');
        return;
      }
      setLimit(l); setCheck(c);
    } catch {
      setLoadError('Failed to load credit limit.');
    }
  }, [customerId]);

  useEffect(() => { load(); }, [load, refreshKey]);

  const parsed = Number(amount);
  const amountValid = amount.trim() !== '' && Number.isFinite(parsed) && parsed >= 0 && decimalOk(amount);

  const submitRequest = async (e: FormEvent) => {
    e.preventDefault();
    if (!amountValid) { setFormError('Enter a limit of zero or more (up to 2 decimals).'); return; }
    setFormError(null); setBusy(true);
    try {
      await creditLimitService.request(customerId, parsed, notes.trim() || undefined);
      setAmount(''); setNotes('');
      await load();
    } catch (err: any) {
      setFormError(err?.response?.data?.error ?? 'Could not create the credit-limit request.');
    } finally { setBusy(false); }
  };

  const reject = async (entry: CreditLimitHistoryEntry) => {
    const reason = window.prompt('Reason for rejecting this credit-limit request:');
    if (!reason || !reason.trim()) return;
    try {
      await creditLimitService.reject(entry.id, reason.trim());
      await load();
    } catch (err: any) {
      setFormError(err?.response?.data?.error ?? 'Could not reject the request.');
    }
  };

  const approved = limit?.currentApprovedLimit;
  const enabled = approved != null && approved > 0;

  return (
    <div style={{ marginBottom: '20px' }} data-testid="credit-limit-card">
      <h2 style={{ fontSize: '15px', fontWeight: 700, color: 'var(--rs-neutral-900)', margin: '0 0 12px' }}>Credit Limit</h2>
      <div style={{ background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: '18px 20px', display: 'flex', flexDirection: 'column', gap: '14px' }}>
        {loadError && <div style={errBox}>{loadError}</div>}

        <div style={{ display: 'grid', gridTemplateColumns: 'repeat(4, 1fr)', gap: '12px' }}>
          {[
            ['Credit sales', enabled ? 'Enabled' : 'Not enabled'],
            ['Approved limit', approved != null ? inr(approved) : '—'],
            ['Current exposure', check ? inr(check.currentExposure) : '—'],
            ['Available credit', check && enabled ? inr(check.availableCredit) : '—'],
          ].map(([label, value]) => (
            <div key={label}>
              <div style={{ fontSize: '11px', fontWeight: 600, textTransform: 'uppercase', color: 'var(--rs-neutral-600)', marginBottom: '4px' }}>{label}</div>
              <div style={{ fontSize: '16px', fontWeight: 700, color: label === 'Credit sales' ? (enabled ? 'var(--rs-success)' : 'var(--rs-neutral-600)') : 'var(--rs-neutral-900)' }}
                data-testid={`credit-${label.toLowerCase().replace(/\s+/g, '-')}`}>{value}</div>
            </div>
          ))}
        </div>

        <form onSubmit={submitRequest} style={{ display: 'flex', gap: '10px', alignItems: 'flex-end', flexWrap: 'wrap' }}>
          <div style={{ flex: '0 0 180px' }}>
            <label style={{ display: 'block', fontSize: '13px', fontWeight: 500, marginBottom: '4px' }}>New limit (₹)</label>
            <input type="number" min="0" step="0.01" value={amount} onChange={e => setAmount(e.target.value)} style={input} data-testid="credit-limit-amount" />
          </div>
          <div style={{ flex: '1 1 220px' }}>
            <label style={{ display: 'block', fontSize: '13px', fontWeight: 500, marginBottom: '4px' }}>Notes (optional)</label>
            <input type="text" value={notes} onChange={e => setNotes(e.target.value)} style={input} data-testid="credit-limit-notes" />
          </div>
          <button type="submit" disabled={busy || !amountValid} style={{ ...btn(true), padding: '9px 14px', opacity: busy || !amountValid ? 0.6 : 1 }} data-testid="credit-limit-request">
            {busy ? 'Requesting...' : 'Request limit change'}
          </button>
        </form>
        {formError && <div style={errBox} data-testid="credit-limit-error">{formError}</div>}

        {limit && limit.history.length > 0 && (
          <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '13px' }}>
            <thead>
              <tr style={{ background: 'var(--rs-neutral-100)' }}>
                {['Requested', 'Amount', 'State', 'Approved', 'Note', ''].map(h => (
                  <th key={h} style={{ padding: '8px 10px', textAlign: 'left', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-600)', textTransform: 'uppercase', borderBottom: '1px solid var(--rs-neutral-300)' }}>{h}</th>
                ))}
              </tr>
            </thead>
            <tbody>
              {limit.history.map(h => (
                <tr key={h.id} style={{ borderBottom: '1px solid var(--rs-neutral-300)' }}>
                  <td style={{ padding: '8px 10px' }}>{when(h.requestedAt)}</td>
                  <td style={{ padding: '8px 10px', fontWeight: 600 }}>{inr(h.requestedAmount)}</td>
                  <td style={{ padding: '8px 10px' }}>{h.state}</td>
                  <td style={{ padding: '8px 10px' }}>{h.approvedAt ? `${inr(h.approvedAmount ?? 0)} · ${when(h.approvedAt)}` : '—'}</td>
                  <td style={{ padding: '8px 10px', color: 'var(--rs-neutral-600)' }}>{h.rejectionReason ?? ''}</td>
                  <td style={{ padding: '8px 10px', whiteSpace: 'nowrap' }}>
                    {h.state === 'Pending' && (
                      <span style={{ display: 'inline-flex', gap: '6px' }}>
                        <button onClick={() => setApproving(h)} style={btn(false)} data-testid={`credit-limit-approve-${h.id}`}>Approve</button>
                        <button onClick={() => reject(h)} style={btn(false, true)} data-testid={`credit-limit-reject-${h.id}`}>Reject</button>
                      </span>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>

      {approving && (
        <ApproveDialog entry={approving} onCancel={() => setApproving(null)} onDone={() => { setApproving(null); load(); }} />
      )}
    </div>
  );
}

function decimalOk(s: string) {
  const parts = s.trim().split('.');
  return parts.length === 1 || (parts.length === 2 && parts[1].length <= 2);
}
