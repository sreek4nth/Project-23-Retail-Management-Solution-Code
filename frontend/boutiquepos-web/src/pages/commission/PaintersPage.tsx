// W5 slice 1 (NR-19, ADM-13; check W5-01): painters and their commission (owner or manager).
// A mechanism only: the commission rule (DEC-08) is not an approved customer policy. With no rule nothing is
// earned; a rule starts when the owner saves it. Earned, taken back and paid rows come from posted bills, returns,
// voids and manual payouts; the balance is their sum. A payout is never more than the balance.
import { useEffect, useState } from 'react';
import { useAuth } from '../../auth/useAuth';
import { getApiError } from '../../api/apiError';
import { DeniedNotice, LoadingNotice, ScrollBox, UncertainNotice } from '../../components/common/StateNotices';
import { basisLabel, commissionService, kindLabel } from '../../services/commission/commissionService';
import { UncertainResult } from '../../services/operations/operationKey';
import { useShop } from '../../shop/ShopContext';
import type { CommissionBasis, CommissionRuleItem, PainterItem, PainterStatement } from '../../types/commission';

const inr = (n: number | null | undefined) => (n == null ? '—' : (n < 0 ? '−' : '') + '₹' + Math.abs(n).toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 }));
const when = (iso: string) => new Date(iso).toLocaleString('en-IN', { day: '2-digit', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' });

export default function PaintersPage() {
  const { user } = useAuth();
  const { currentShop } = useShop();
  const isOwner = user?.role === 'BoutiqueOwner';
  const [painters, setPainters] = useState<PainterItem[] | null>(null);
  const [rules, setRules] = useState<CommissionRuleItem[]>([]);
  const [denied, setDenied] = useState('');
  const [error, setError] = useState('');
  const [message, setMessage] = useState('');
  const [refresh, setRefresh] = useState(0);

  // New painter / edit
  const [edit, setEdit] = useState<{ painterId?: string; name: string; mobile: string; note: string; isActive: boolean } | null>(null);
  // Rule (owner)
  const [basis, setBasis] = useState<CommissionBasis>('TaxableValue');
  const [rate, setRate] = useState('');
  const [ruleNote, setRuleNote] = useState('');
  // Statement and payout
  const [statement, setStatement] = useState<PainterStatement | null>(null);
  const [payAmount, setPayAmount] = useState('');
  const [payMode, setPayMode] = useState<'Cash' | 'UPI'>('Cash');
  const [payRef, setPayRef] = useState('');
  const [busy, setBusy] = useState(false);
  const [uncertainKey, setUncertainKey] = useState('');

  useEffect(() => {
    let stale = false;
    setError('');
    Promise.all([commissionService.painters(true), commissionService.rules()])
      .then(([p, r]) => { if (!stale) { setPainters(p); setRules(r); } })
      .catch((err) => {
        if (stale) return;
        const e = getApiError(err);
        if (e.status === 403) setDenied(e.message); else setError(e.message);
      });
    return () => { stale = true; };
  }, [refresh]);

  const openStatement = async (painterId: string) => {
    setError(''); setMessage(''); setUncertainKey('');
    setStatement(null);
    try { setStatement(await commissionService.statement(painterId)); }
    catch (err) { setError(getApiError(err).message); }
  };

  const savePainter = async () => {
    if (!edit) return;
    setBusy(true); setError(''); setMessage('');
    try {
      await commissionService.savePainter({ painterId: edit.painterId, name: edit.name.trim(), mobile: edit.mobile.trim() || undefined, note: edit.note.trim() || undefined, isActive: edit.isActive });
      setMessage(edit.painterId ? 'Painter changed.' : 'Painter added.');
      setEdit(null);
      setRefresh((n) => n + 1);
    } catch (err) { setError(getApiError(err).message); } finally { setBusy(false); }
  };

  const saveRule = async () => {
    setBusy(true); setError(''); setMessage('');
    try {
      const r = await commissionService.setRule(basis, basis === 'Stopped' ? 0 : Number(rate), ruleNote.trim() || undefined);
      setMessage(`Commission rule version ${r.version} saved. It applies to bills from now on.`);
      setRate(''); setRuleNote('');
      setRefresh((n) => n + 1);
    } catch (err) { setError(getApiError(err).message); } finally { setBusy(false); }
  };

  const pay = async () => {
    if (!statement) return;
    setBusy(true); setError(''); setMessage(''); setUncertainKey('');
    try {
      const s = await commissionService.pay(statement.painter.painterId, {
        amount: Number(payAmount), paymentMode: payMode, reference: payMode === 'UPI' ? payRef.trim() : undefined, shopId: currentShop?.shopId,
      });
      setStatement(s);
      setPayAmount(''); setPayRef('');
      setMessage(`Paid. Balance now ${inr(s.painter.balance)}.`);
      setRefresh((n) => n + 1);
    } catch (err) {
      if (err instanceof UncertainResult) { setUncertainKey(err.operationKey); return; }
      setError(getApiError(err).message);
    } finally { setBusy(false); }
  };

  if (denied) return <div className="rms-page"><h2>Painters</h2><DeniedNotice message={denied} /></div>;
  const current = rules[0];
  const amountOk = Number(payAmount) > 0 && (payMode === 'Cash' || payRef.trim().length >= 3);

  return (
    <div className="rms-page">
      <h2>Painters and commission</h2>
      <p className="rms-muted">
        Commission is worked out only from posted bills linked to a painter, by the rule in force when the bill was made.
        A return or a voided bill takes its share back. The rule is not an approved customer policy until the owner and accountant confirm it (DEC-08).
      </p>

      <section className="rms-card" data-testid="commission-rule">
        <h3>Commission rule</h3>
        {current
          ? <p>Now: <strong>{basisLabel[current.basis]}{current.basis !== 'Stopped' ? ` – ${current.ratePercent}%` : ''}</strong> (version {current.version}, from {when(current.effectiveFrom)}, by {current.setBy})</p>
          : <p data-testid="no-rule"><strong>No rule set.</strong> No commission is earned until the owner sets one.</p>}
        {isOwner && (
          <div className="rms-form">
            <label>
              How it is worked out
              <select value={basis} onChange={(e) => setBasis(e.target.value as CommissionBasis)} aria-label="Commission basis">
                {(['TaxableValue', 'BillTotal', 'Stopped'] as CommissionBasis[]).map((b) => <option key={b} value={b}>{basisLabel[b]}</option>)}
              </select>
            </label>
            {basis !== 'Stopped' && (
              <label>
                Percent
                <input value={rate} onChange={(e) => setRate(e.target.value)} inputMode="decimal" aria-label="Commission percent" />
              </label>
            )}
            <label>
              Note (optional)
              <input value={ruleNote} onChange={(e) => setRuleNote(e.target.value)} aria-label="Rule note" />
            </label>
            <button type="button" disabled={busy || (basis !== 'Stopped' && !(Number(rate) > 0))} onClick={saveRule}>Save as a new version (from now)</button>
          </div>
        )}
        {rules.length > 1 && (
          <details>
            <summary>Earlier versions</summary>
            <ul>{rules.slice(1).map((r) => <li key={r.ruleId}>v{r.version}: {basisLabel[r.basis]}{r.basis !== 'Stopped' ? ` ${r.ratePercent}%` : ''}, from {when(r.effectiveFrom)}, by {r.setBy}</li>)}</ul>
          </details>
        )}
      </section>

      <section className="rms-card" style={{ marginTop: '12px' }}>
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
          <h3>Painters</h3>
          <button type="button" onClick={() => setEdit({ name: '', mobile: '', note: '', isActive: true })}>Add painter</button>
        </div>
        {edit && (
          <div className="rms-form" data-testid="painter-form">
            <label>Name<input value={edit.name} onChange={(e) => setEdit({ ...edit, name: e.target.value })} aria-label="Painter name" /></label>
            <label>Mobile (optional)<input value={edit.mobile} onChange={(e) => setEdit({ ...edit, mobile: e.target.value })} inputMode="numeric" aria-label="Painter mobile" /></label>
            <label>Note (optional)<input value={edit.note} onChange={(e) => setEdit({ ...edit, note: e.target.value })} aria-label="Painter note" /></label>
            <label><input type="checkbox" checked={edit.isActive} onChange={(e) => setEdit({ ...edit, isActive: e.target.checked })} /> Active</label>
            <button type="button" disabled={busy || edit.name.trim().length < 2} onClick={savePainter}>Save painter</button>
            <button type="button" onClick={() => setEdit(null)}>Cancel</button>
          </div>
        )}
        {!painters && !error && <LoadingNotice what="painters" />}
        {painters && painters.length === 0 && <p className="rms-muted">No painters yet.</p>}
        {painters && painters.length > 0 && (
          <ScrollBox>
            <table className="rms-data-table" style={{ width: '100%', borderCollapse: 'collapse', fontSize: '13px' }}>
              <thead><tr><th>Painter</th><th>Bills</th><th style={{ textAlign: 'right' }}>Earned</th><th style={{ textAlign: 'right' }}>Taken back</th><th style={{ textAlign: 'right' }}>Paid</th><th style={{ textAlign: 'right' }}>Balance</th><th /></tr></thead>
              <tbody>
                {painters.map((p) => (
                  <tr key={p.painterId} style={{ opacity: p.isActive ? 1 : 0.6 }}>
                    <td>{p.name}{p.isActive ? '' : ' (inactive)'}{p.mobile ? <div className="rms-muted" style={{ fontSize: '12px' }}>{p.mobile}</div> : null}</td>
                    <td>{p.linkedBills ?? 0}</td>
                    <td style={{ textAlign: 'right' }}>{inr(p.earned)}</td>
                    <td style={{ textAlign: 'right' }}>{inr(p.adjusted)}</td>
                    <td style={{ textAlign: 'right' }}>{inr(p.paid)}</td>
                    <td style={{ textAlign: 'right', fontWeight: 600 }}>{inr(p.balance)}</td>
                    <td>
                      <button type="button" onClick={() => void openStatement(p.painterId)}>Statement</button>{' '}
                      <button type="button" onClick={() => setEdit({ painterId: p.painterId, name: p.name, mobile: p.mobile ?? '', note: p.note ?? '', isActive: p.isActive })}>Edit</button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </ScrollBox>
        )}
      </section>

      {statement && (
        <section className="rms-card" style={{ marginTop: '12px' }} data-testid="painter-statement">
          <h3>Statement: {statement.painter.name}</h3>
          <p>
            Earned {inr(statement.painter.earned)} · Taken back {inr(statement.painter.adjusted)} · Paid {inr(statement.painter.paid)} ·{' '}
            <strong>Balance {inr(statement.painter.balance)}</strong>
          </p>
          {statement.unearnedBills > 0 && (
            <p className="rms-muted" data-testid="unearned-bills">
              {statement.unearnedBills} linked bill(s) earned nothing: no rule was in force when they were made, or the rule was stopped.
            </p>
          )}
          <ScrollBox>
            <table className="rms-data-table" style={{ width: '100%', borderCollapse: 'collapse', fontSize: '13px' }}>
              <thead><tr><th>When</th><th>What</th><th>Bill / reference</th><th>Rule</th><th style={{ textAlign: 'right' }}>On</th><th style={{ textAlign: 'right' }}>Amount</th></tr></thead>
              <tbody>
                {statement.entries.map((e) => (
                  <tr key={e.entryId}>
                    <td>{when(e.occurredAt)}</td>
                    <td>{kindLabel[e.kind] ?? e.kind}</td>
                    <td>{e.document ?? '—'}</td>
                    <td>{e.ruleVersion ? `v${e.ruleVersion}` : '—'}</td>
                    <td style={{ textAlign: 'right' }}>{e.kind === 'Payout' ? '' : inr(e.baseAmount)}</td>
                    <td style={{ textAlign: 'right' }}>{inr(e.amount)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </ScrollBox>
          {statement.moreEntries && <p className="rms-muted">Only the latest rows are shown.</p>}

          <h4>Pay commission (manual)</h4>
          <p className="rms-muted">Never more than the balance. Cash comes out of your open shift's drawer. Nothing is paid automatically.</p>
          <div className="rms-form">
            <label>Amount<input value={payAmount} onChange={(e) => setPayAmount(e.target.value)} inputMode="decimal" aria-label="Payout amount" /></label>
            <label>
              Paid by
              <select value={payMode} onChange={(e) => setPayMode(e.target.value as 'Cash' | 'UPI')} aria-label="Payout mode">
                <option value="Cash">Cash (from my drawer)</option>
                <option value="UPI">UPI / bank (with reference)</option>
              </select>
            </label>
            {payMode === 'UPI' && <label>Reference<input value={payRef} onChange={(e) => setPayRef(e.target.value)} aria-label="Payout reference" /></label>}
            <button type="button" disabled={busy || !amountOk} onClick={pay}>Record payout</button>
          </div>
          {uncertainKey && <UncertainNotice operationKey={uncertainKey} onCheck={() => void openStatement(statement.painter.painterId)} />}
        </section>
      )}

      {message && <p className="rms-success" role="status">{message}</p>}
      {error && <p className="rms-error" role="alert">{error}</p>}
    </div>
  );
}
