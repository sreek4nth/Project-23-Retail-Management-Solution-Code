// W4 slice 4 (NR-18, CTL-04; W4-03): the printable DayBook of one shop for one business day.
// Drawer cash, non-cash and credit are shown apart; counted cash and the variance come from the shift closes
// and are never balanced away. "Close day" writes a version; anything posted after it is listed as a late
// posting and as a change against the closed version, and closing again needs a note. Owner or manager only;
// the server checks every rule again (shop access, open shifts, note).
import { useCallback, useEffect, useRef, useState } from 'react';
import { DeniedNotice, LoadingNotice, ScrollBox, UncertainNotice } from '../../components/common/StateNotices';
import { UncertainResult } from '../../services/operations/operationKey';
import { useShop } from '../../shop/ShopContext';
import { daybookService } from '../../services/daybook/daybookService';
import type { DayBookLine, DayBookReport, ExpenseMode } from '../../types/daybook';
import { getApiError } from '../../api/apiError';
import TenderChecksPanel from '../../components/daybook/TenderChecksPanel';

// W4 slice 9a (F-08): a minus goes before the rupee sign (−₹10.00, not ₹-10.00).
const inr = (n: number) => (n < 0 ? '−' : '') + '₹' + Math.abs(n).toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
const time = (iso: string) => new Date(iso).toLocaleString('en-IN', { dateStyle: 'medium', timeStyle: 'short' });

// The business day before the usual 04:00 cutoff is still yesterday; the server decides the real day.
function businessToday(): string {
  const d = new Date(Date.now() - 4 * 60 * 60 * 1000);
  const pad = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
}

const STATUS_TEXT: Record<DayBookReport['status'], string> = {
  Open: 'Not closed',
  Closed: 'Closed',
  ChangedAfterClose: 'Changed after close',
};

const box: React.CSSProperties = { border: '1px solid var(--rs-neutral-200)', borderRadius: 'var(--rs-radius)', padding: '12px 16px', marginBottom: '16px', background: 'var(--rs-white)' };
const h3: React.CSSProperties = { fontSize: '15px', margin: '0 0 8px 0' };
const row: React.CSSProperties = { display: 'flex', justifyContent: 'space-between', padding: '4px 0', fontSize: '14px', borderBottom: '1px solid var(--rs-neutral-100)' };
const input: React.CSSProperties = { border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: '6px 10px', fontSize: '14px' };

function Lines({ lines, testId }: { lines: DayBookLine[]; testId: string }) {
  return (
    <div data-testid={testId}>
      {lines.map(l => (
        <div key={l.key} style={l.key === 'ExpectedCash' ? { ...row, fontWeight: 700 } : row} data-testid={`line-${l.key}`}>
          <span>{l.label}</span><span>{inr(l.amount)}</span>
        </div>
      ))}
    </div>
  );
}

export default function DayBookPage() {
  const { scope, currentShop } = useShop();
  const shops = scope?.shops ?? [];
  // W4 slice 9a (F-06): a link (from the exception list) may name the shop and the business day.
  const [linked] = useState(() => new URLSearchParams(window.location.search));
  const [shopId, setShopId] = useState<string>(linked.get('shopId') ?? currentShop?.shopId ?? '');
  const [date, setDate] = useState(() => (/^\d{4}-\d{2}-\d{2}$/.test(linked.get('date') ?? '') ? linked.get('date')! : businessToday()));
  const [book, setBook] = useState<DayBookReport | null>(null);
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);
  const [note, setNote] = useState('');
  const [exp, setExp] = useState({ category: '', description: '', amount: '', mode: 'UPI' as ExpenseMode, reference: '' });
  // W4 slice 8 (UX-05): truthful loading, no stale book from another shop or day, denied and lost-answer states.
  const [loading, setLoading] = useState(false);
  const [denied, setDenied] = useState('');
  const [uncertainKey, setUncertainKey] = useState('');
  const request = useRef(0);

  const fail = (err: unknown, fallback: string) => {
    if (err instanceof UncertainResult) { setUncertainKey(err.operationKey); return; }
    const info = getApiError(err, fallback);
    if (info.status === 403) setDenied(info.message); else setError(info.message);
  };

  useEffect(() => { if (!shopId && currentShop) setShopId(currentShop.shopId); }, [currentShop, shopId]);

  const load = useCallback(async () => {
    if (!shopId) return;
    const mine = ++request.current;   // an older answer (other shop or day) is ignored
    setError(''); setDenied(''); setLoading(true);
    try {
      const b = await daybookService.get(shopId, date);
      if (mine === request.current) setBook(b);
    } catch (err) {
      if (mine === request.current) { setBook(null); fail(err, 'Could not load the DayBook.'); }
    } finally { if (mine === request.current) setLoading(false); }
  }, [shopId, date]); // eslint-disable-line react-hooks/exhaustive-deps
  useEffect(() => { setBook(null); setUncertainKey(''); }, [shopId, date]);
  useEffect(() => { void load(); }, [load]);

  const closeDay = async () => {
    if (!book) return;
    if (book.closes.length > 0 && note.trim().length < 3) { setError('This day is already closed. Give a note to close it again.'); return; }
    setBusy(true); setError(''); setUncertainKey('');
    try { setBook(await daybookService.close(shopId, date, note.trim())); setNote(''); }
    catch (err) { fail(err, 'Could not close the day.'); }
    finally { setBusy(false); }
  };

  const addExpense = async (e: React.FormEvent) => {
    e.preventDefault();
    const amount = Number(exp.amount);
    if (exp.category.trim().length < 2) { setError('Give a category for the expense (for example Tea or Courier).'); return; }
    if (!(amount > 0)) { setError('The expense amount must be more than zero.'); return; }
    setBusy(true); setError(''); setUncertainKey('');
    try {
      await daybookService.recordExpense({
        shopId, category: exp.category.trim(), description: exp.description.trim() || undefined, amount,
        paymentMode: exp.mode, reference: exp.reference.trim() || undefined,
      });
      setExp({ category: '', description: '', amount: '', mode: exp.mode, reference: '' });
      await load();
    } catch (err) { fail(err, 'Could not record the expense.'); }
    finally { setBusy(false); }
  };

  const shop = shops.find(s => s.shopId === shopId);

  return (
    <div style={{ padding: '32px', maxWidth: '860px' }}>
      <style>{'@media print { nav, aside, header.rms-topbar, .no-print { display: none !important; } body { background: #fff; } }'}</style>
      <h2 style={{ fontSize: '22px', fontWeight: 700, margin: '0 0 6px 0' }}>DayBook</h2>
      <p className="no-print" style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: '0 0 16px 0' }}>
        One shop, one business day. Drawer cash, non-cash and credit are kept apart. A variance is shown as it is.
      </p>

      <div className="no-print" style={{ display: 'flex', gap: '12px', alignItems: 'flex-end', flexWrap: 'wrap', marginBottom: '16px' }}>
        <label style={{ fontSize: '13px' }}>Shop<br />
          <select aria-label="Shop" value={shopId} onChange={e => setShopId(e.target.value)} style={input}>
            {!shopId && <option value="">Choose a shop</option>}
            {shops.map(s => <option key={s.shopId} value={s.shopId}>{s.code} · {s.name}</option>)}
          </select>
        </label>
        <label style={{ fontSize: '13px' }}>Business date<br />
          <input aria-label="Business date" type="date" value={date} onChange={e => setDate(e.target.value)} style={input} />
        </label>
        <button type="button" onClick={() => window.print()} disabled={!book}>Print</button>
      </div>

      {error && <p role="alert" style={{ color: 'var(--rs-danger)', fontSize: '13px' }}>{error}</p>}
      {denied && <DeniedNotice message={denied} />}
      {uncertainKey && <UncertainNotice operationKey={uncertainKey} onCheck={() => void load()} />}
      {loading && !book && <LoadingNotice what="the DayBook" />}

      {book && (
        <>
          <div style={{ ...box, display: 'flex', justifyContent: 'space-between', flexWrap: 'wrap', gap: '8px' }}>
            <div>
              <strong>{book.shopCode} · {book.shopName}</strong><br />
              <span style={{ fontSize: '13px' }}>Books of {book.legalEntityName || shop?.legalEntityName || '—'}</span><br />
              <span style={{ fontSize: '13px' }}>Business date {book.businessDate} (day changes at {book.cutoffLocal.slice(0, 5)}, {book.timezoneId})</span>
            </div>
            <div style={{ textAlign: 'right', fontSize: '13px' }}>
              <span data-testid="daybook-status" style={{ fontWeight: 700, color: book.status === 'ChangedAfterClose' ? 'var(--rs-danger)' : undefined }}>
                {STATUS_TEXT[book.status]}{book.closes.length > 0 && ` (version ${book.closes[book.closes.length - 1].version})`}
              </span><br />
              Printed {time(book.generatedAt)}
            </div>
          </div>

          <div style={box}>
            <h3 style={h3}>Cash drawer</h3>
            <Lines lines={book.drawer} testId="daybook-drawer" />
            <div style={row}><span>Counted cash</span><span data-testid="daybook-counted">{book.countedCash === null ? (book.openShifts > 0 ? `${book.openShifts} shift(s) still open` : 'No shift') : inr(book.countedCash)}</span></div>
            <div style={{ ...row, fontWeight: 700 }}>
              <span>Variance (counted − expected)</span>
              <span data-testid="daybook-variance" style={{ color: book.variance && book.variance !== 0 ? 'var(--rs-danger)' : undefined }}>
                {book.variance === null ? '—' : `${inr(book.variance)}${book.variance < 0 ? ' short' : book.variance > 0 ? ' over' : ''}`}
              </span>
            </div>
          </div>

          <div style={box}>
            <h3 style={h3}>Not in the drawer</h3>
            <Lines lines={book.nonCash} testId="daybook-noncash" />
            <h3 style={{ ...h3, marginTop: '12px' }}>Credit</h3>
            <Lines lines={book.credit} testId="daybook-credit" />
          </div>

          {book.shifts.length > 0 && (
            <div style={box}>
              <h3 style={h3}>Shifts</h3>
              <ScrollBox><table className="rms-data-table" style={{ width: '100%', fontSize: '13px', borderCollapse: 'collapse' }}>
                <thead><tr style={{ textAlign: 'left' }}><th>Cashier</th><th>Status</th><th>Float</th><th>Expected</th><th>Counted</th><th>Variance</th><th>Reason</th><th>Notes and coins</th></tr></thead>
                <tbody>
                  {book.shifts.map(s => (
                    <tr key={s.shiftId} style={{ borderTop: '1px solid var(--rs-neutral-200)' }}>
                      <td>{s.cashier}</td><td>{s.status}{s.closeVersion && s.closeVersion > 1 ? ` (v${s.closeVersion})` : ''}</td>
                      <td>{inr(s.openingFloat)}</td><td>{s.expectedCash === null ? '—' : inr(s.expectedCash)}</td>
                      <td>{s.countedCash === null ? '—' : inr(s.countedCash)}</td><td>{s.variance === null ? '—' : inr(s.variance)}</td>
                      <td>{s.varianceReason ?? ''}</td>
                      <td>{s.denominations && s.denominations.length > 0 ? s.denominations.map(d => `₹${d.value}×${d.count}`).join(' ') : '—'}</td>
                    </tr>
                  ))}
                </tbody>
              </table></ScrollBox>
            </div>
          )}

          <div style={box}>
            <h3 style={h3}>UPI and card payments</h3>
            <TenderChecksPanel shopId={shopId} date={date} />
          </div>

          <div style={box}>
            <h3 style={h3}>Expenses</h3>
            {book.expenses.length === 0 ? <p style={{ fontSize: '13px' }}>No expenses.</p> : (
              <ScrollBox><table className="rms-data-table" style={{ width: '100%', fontSize: '13px', borderCollapse: 'collapse' }} data-testid="daybook-expenses">
                <thead><tr style={{ textAlign: 'left' }}><th>Time</th><th>Category</th><th>Description</th><th>Paid by</th><th style={{ textAlign: 'right' }}>Amount</th><th>Recorded by</th></tr></thead>
                <tbody>
                  {book.expenses.map(x => (
                    <tr key={x.expenseId} style={{ borderTop: '1px solid var(--rs-neutral-200)' }}>
                      <td>{time(x.recordedAt)}</td><td>{x.category}</td><td>{x.description ?? ''}</td>
                      <td>{x.paymentMode}{x.reference ? ` ${x.reference}` : ''}{x.fromDrawer ? ' (drawer)' : ''}</td>
                      <td style={{ textAlign: 'right' }}>{inr(x.amount)}</td><td>{x.recordedBy}</td>
                    </tr>
                  ))}
                </tbody>
              </table></ScrollBox>
            )}
            <form className="no-print" onSubmit={addExpense} style={{ display: 'flex', gap: '8px', flexWrap: 'wrap', marginTop: '10px', alignItems: 'center' }}>
              <input aria-label="Expense category" placeholder="Category" value={exp.category} onChange={e => setExp({ ...exp, category: e.target.value })} style={{ ...input, width: '130px' }} />
              <input aria-label="Expense description" placeholder="Description" value={exp.description} onChange={e => setExp({ ...exp, description: e.target.value })} style={{ ...input, width: '180px' }} />
              <input aria-label="Expense amount" placeholder="Amount" inputMode="decimal" value={exp.amount} onChange={e => setExp({ ...exp, amount: e.target.value })} style={{ ...input, width: '90px' }} />
              <select aria-label="Paid by" value={exp.mode} onChange={e => setExp({ ...exp, mode: e.target.value as ExpenseMode })} style={input}>
                <option value="UPI">UPI</option><option value="Card">Card</option><option value="Cash">Cash (from my open shift)</option>
              </select>
              <input aria-label="Expense reference" placeholder="Reference" value={exp.reference} onChange={e => setExp({ ...exp, reference: e.target.value })} style={{ ...input, width: '110px' }} />
              <button type="submit" disabled={busy}>Add expense</button>
            </form>
            <p className="no-print" style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', margin: '6px 0 0 0' }}>
              The category is only a label; it is not posted to any account. An expense goes on today&apos;s business day.
            </p>
          </div>

          {(book.latePostings.length > 0 || book.changes.length > 0) && (
            <div style={{ ...box, borderColor: 'var(--rs-danger)' }} data-testid="daybook-after-close">
              <h3 style={h3}>Posted after the close (version {book.closes[book.closes.length - 1]?.version})</h3>
              {book.latePostings.map((p, i) => (
                <div key={i} style={row}><span>{time(p.at)} · {p.kind} · {p.detail}</span><span>{inr(p.amount)}</span></div>
              ))}
              {book.changes.map(c => (
                <div key={c.key} style={row}><span>{c.label}</span><span>{inr(c.atClose)} → {inr(c.now)}</span></div>
              ))}
            </div>
          )}

          {book.closes.length > 0 && (
            <div style={box}>
              <h3 style={h3}>Closes</h3>
              {book.closes.map(c => (
                <div key={c.closeId} style={row} data-testid={`close-v${c.version}`}>
                  <span>Version {c.version} · {time(c.closedAt)} · {c.closedBy}{c.note ? ` · ${c.note}` : ''}</span>
                  <span>Expected {inr(c.expectedCash)} · Counted {c.countedCash === null ? '—' : inr(c.countedCash)} · Variance {c.variance === null ? '—' : inr(c.variance)}</span>
                </div>
              ))}
            </div>
          )}

          <div className="no-print" style={{ display: 'flex', gap: '8px', alignItems: 'center' }}>
            {book.closes.length > 0 && (
              <input aria-label="Note for closing again" placeholder="Why close again?" value={note} onChange={e => setNote(e.target.value)} style={{ ...input, width: '260px' }} />
            )}
            <button type="button" onClick={() => void closeDay()} disabled={busy || book.openShifts > 0}>
              {book.closes.length > 0 ? 'Close again' : 'Close day'}
            </button>
            {book.openShifts > 0 && <span style={{ fontSize: '13px' }}>Close every shift of this day first.</span>}
          </div>
        </>
      )}
    </div>
  );
}
