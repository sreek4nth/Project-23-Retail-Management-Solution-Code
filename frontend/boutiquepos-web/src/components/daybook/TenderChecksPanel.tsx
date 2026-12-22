// W4 slice 5 (CTL-06, ENG-15, OPS-07; W4-05): UPI and card payments of the shop's day. "Recorded" means the
// cashier recorded it; it is not a bank or provider check. An owner or manager marks each one Matched (with the
// statement reference) or Exception (with a note). The server keeps every check and refuses a statement
// reference that is already matched to another payment.
import { useCallback, useEffect, useRef, useState } from 'react';
import { DeniedNotice, LoadingNotice, ScrollBox, UncertainNotice } from '../common/StateNotices';
import { UncertainResult } from '../../services/operations/operationKey';
import { daybookService } from '../../services/daybook/daybookService';
import type { TenderItem, TenderList } from '../../types/daybook';
import { getApiError } from '../../api/apiError';

const inr = (n: number) => '₹' + n.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
const STATE_TEXT = { Recorded: 'Not checked', Matched: 'Matched', Exception: 'Exception' } as const;

export default function TenderChecksPanel({ shopId, date, onChanged }: { shopId: string; date: string; onChanged?: () => void }) {
  const [list, setList] = useState<TenderList | null>(null);
  const [error, setError] = useState('');
  const [open, setOpen] = useState<{ id: string; state: 'Matched' | 'Exception' } | null>(null);
  const [text, setText] = useState('');
  const [busy, setBusy] = useState(false);
  const [onlyExceptions, setOnlyExceptions] = useState(false);
  // W4 slice 8 (UX-05): no stale list from another shop or day; denied and lost-answer states.
  const [denied, setDenied] = useState('');
  const [uncertainKey, setUncertainKey] = useState('');
  const request = useRef(0);

  const load = useCallback(async () => {
    const mine = ++request.current;
    setError(''); setDenied('');
    try {
      const l = await daybookService.getTenders(shopId, date);
      if (mine === request.current) setList(l);
    } catch (err) {
      if (mine !== request.current) return;
      setList(null);
      const info = getApiError(err, 'Could not load the UPI and card payments.');
      if (info.status === 403) setDenied(info.message); else setError(info.message);
    }
  }, [shopId, date]);
  useEffect(() => { setList(null); setUncertainKey(''); void load(); }, [load]);

  const save = async (item: TenderItem) => {
    if (!open) return;
    const value = text.trim();
    if (open.state === 'Matched' && value.length < 3) { setError('Enter the reference from the bank or provider statement.'); return; }
    if (open.state === 'Exception' && value.length < 3) { setError('Say what is wrong with this payment.'); return; }
    setBusy(true); setError(''); setUncertainKey('');
    try {
      await daybookService.checkTender({
        sourceType: item.sourceType, sourceId: item.sourceId, state: open.state,
        settlementReference: open.state === 'Matched' ? value : undefined,
        note: open.state === 'Exception' ? value : undefined,
      });
      setOpen(null); setText('');
      await load();
      onChanged?.();
    } catch (err) {
      if (err instanceof UncertainResult) setUncertainKey(err.operationKey);
      else setError(getApiError(err, 'Could not save the check.').message);
    }
    finally { setBusy(false); }
  };

  if (denied) return <DeniedNotice message={denied} />;
  if (!list) return error ? <p role="alert" style={{ color: 'var(--rs-danger)', fontSize: '13px' }}>{error}</p> : <LoadingNotice what="the UPI and card payments" />;
  const items = onlyExceptions ? list.items.filter(i => i.state === 'Exception') : list.items;
  return (
    <div data-testid="tender-checks">
      <p style={{ fontSize: '13px', margin: '0 0 8px 0' }} data-testid="tender-totals">
        {list.totals.map(t => `${STATE_TEXT[t.state]}: ${t.count} (${inr(t.amount)})`).join(' · ')}
      </p>
      <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', margin: '0 0 8px 0' }}>
        A UPI or card amount on a bill is what the cashier recorded. It is not checked with the bank until it is marked Matched.
      </p>
      <label className="no-print" style={{ fontSize: '13px' }}>
        <input type="checkbox" checked={onlyExceptions} onChange={e => setOnlyExceptions(e.target.checked)} /> Show only exceptions
      </label>
      {error && <p role="alert" style={{ color: 'var(--rs-danger)', fontSize: '13px' }}>{error}</p>}
      {uncertainKey && <UncertainNotice operationKey={uncertainKey} onCheck={() => void load()} />}
      {items.length === 0 ? <p style={{ fontSize: '13px' }}>No UPI or card payments.</p> : (
        <ScrollBox><table className="rms-data-table" style={{ width: '100%', fontSize: '13px', borderCollapse: 'collapse', marginTop: '6px' }}>
          <thead><tr style={{ textAlign: 'left' }}><th>Document</th><th>Mode</th><th>Cashier ref</th><th style={{ textAlign: 'right' }}>Amount</th><th>Check</th><th className="no-print" /></tr></thead>
          <tbody>
            {items.map(item => (
              <tr key={item.sourceId} data-testid={`tender-${item.reference ?? item.sourceId}`} style={{ borderTop: '1px solid var(--rs-neutral-200)', textDecoration: item.cancelled ? 'line-through' : undefined }}>
                <td>{item.document}</td>
                <td>{item.paymentMode}</td>
                <td>{item.reference ?? '—'}</td>
                <td style={{ textAlign: 'right' }}>{inr(item.amount)}</td>
                <td style={{ color: item.state === 'Exception' ? 'var(--rs-danger)' : undefined }}>
                  {STATE_TEXT[item.state]}{item.settlementReference ? ` · ${item.settlementReference}` : ''}{item.note ? ` · ${item.note}` : ''}
                </td>
                <td className="no-print">
                  {open?.id === item.sourceId ? (
                    <form style={{ display: 'inline-flex', gap: '6px' }} onSubmit={e => { e.preventDefault(); void save(item); }}
                      onKeyDown={e => { if (e.key === 'Escape') { setOpen(null); setText(''); } }}>
                      <input autoFocus aria-label={open.state === 'Matched' ? 'Statement reference' : 'What is wrong'} value={text}
                        onChange={e => setText(e.target.value)} placeholder={open.state === 'Matched' ? 'Statement ref' : 'What is wrong'} style={{ width: '140px' }} />
                      <button type="submit" disabled={busy}>Save</button>
                      <button type="button" disabled={busy} onClick={() => { setOpen(null); setText(''); }}>Cancel</button>
                    </form>
                  ) : !item.cancelled && (
                    <span style={{ display: 'inline-flex', gap: '6px' }}>
                      {item.state !== 'Matched' && <button type="button" onClick={() => { setOpen({ id: item.sourceId, state: 'Matched' }); setText(''); setError(''); }}>Matched</button>}
                      {item.state !== 'Exception' && <button type="button" onClick={() => { setOpen({ id: item.sourceId, state: 'Exception' }); setText(''); setError(''); }}>Exception</button>}
                    </span>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table></ScrollBox>
      )}
    </div>
  );
}
