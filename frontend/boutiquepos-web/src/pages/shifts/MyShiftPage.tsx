// C4 P0-6: the cashier's own shift. Cash sales, cash refunds and cash
// collections are refused by the server unless the cashier has an open shift,
// so this page is where a cashier counts in a float and, at the end, counts
// the drawer out. The close is blind: expected cash is shown only after the
// count is submitted.

import { useCallback, useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { shiftsService } from '../../services/shifts/shiftsService';
import { getApiError } from '../../api/apiError';
import { useShop } from '../../shop/ShopContext';
import type { CurrentShift, CloseShiftResponse, CashMovementType, CashMovementReason } from '../../types/shifts';
import DenominationCount, { countLines, countTotal } from '../../components/shifts/DenominationCount';

const card: React.CSSProperties = {
  background: 'var(--rs-white)',
  border: '1px solid var(--rs-neutral-300)',
  borderRadius: 'var(--rs-radius)',
  padding: '20px',
  maxWidth: '520px',
  marginBottom: '16px',
};
const label: React.CSSProperties = { display: 'block', fontSize: '13px', fontWeight: 500, color: 'var(--rs-neutral-900)', marginBottom: '6px' };
const input: React.CSSProperties = { width: '100%', padding: '8px 10px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', fontSize: '14px', boxSizing: 'border-box' };
const primaryBtn: React.CSSProperties = { padding: '10px 18px', background: 'var(--rs-primary)', color: 'var(--rs-white)', border: 'none', borderRadius: 'var(--rs-radius)', fontWeight: 600, cursor: 'pointer' };
const errorBox: React.CSSProperties = { marginTop: '12px', padding: '10px 12px', border: '1px solid var(--rs-danger)', background: '#fff5f5', color: 'var(--rs-danger)', borderRadius: 'var(--rs-radius)', fontSize: '13px' };

// W4 slice 9a (F-08): a minus goes before the rupee sign (−₹10.00, not ₹-10.00).
const inr = (n: number) => `${n < 0 ? '−' : ''}₹${Math.abs(n).toFixed(2)}`;

function parseAmount(raw: string): number | null {
  if (raw.trim() === '') return null;
  const n = Number(raw);
  if (!Number.isFinite(n) || n < 0) return null;
  return Math.round(n * 100) / 100;
}

export default function MyShiftPage() {
  const [shift, setShift] = useState<CurrentShift | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const [floatInput, setFloatInput] = useState('');
  const [opening, setOpening] = useState(false);

  // W2 slice 2a: once the group has shops, a shift is opened at the current shop and one of
  // its counters. The server checks both (and the cashier's Sell access); this only collects them.
  const { scope, currentShop } = useShop();
  const shopsInUse = (scope?.shops.length ?? 0) > 0;
  const counters = currentShop?.counters ?? [];
  const [counterInput, setCounterInput] = useState('');
  const counterId = counters.some((c) => c.counterId === counterInput)
    ? counterInput
    : counters.length === 1 ? counters[0].counterId : '';

  const [countedInput, setCountedInput] = useState('');
  // W4 slice 5: optional note-by-note count (required when the shop's setting says so; the server tells us).
  const [byNotes, setByNotes] = useState(false);
  const [noteCounts, setNoteCounts] = useState<Record<number, string>>({});
  const [reason, setReason] = useState('');
  const [needReason, setNeedReason] = useState(false);
  const [needApproval, setNeedApproval] = useState(false);
  const [managerEmail, setManagerEmail] = useState('');
  const [managerPin, setManagerPin] = useState('');
  const [closing, setClosing] = useState(false);
  const [closed, setClosed] = useState<CloseShiftResponse | null>(null);

  // C4 follow-up: cash movements (Paid In / Paid Out) and reopen existed on
  // the backend with no UI at all.
  const [lastClosedShiftId, setLastClosedShiftId] = useState<string | null>(null);
  const [cmType, setCmType] = useState<CashMovementType>('PaidOut');
  const [cmReason, setCmReason] = useState<CashMovementReason>('PettyExpense');
  const [cmAmount, setCmAmount] = useState('');
  const [cmDetail, setCmDetail] = useState('');
  const [cmSubmitting, setCmSubmitting] = useState(false);
  const [cmMessage, setCmMessage] = useState<string | null>(null);
  const [cmError, setCmError] = useState<string | null>(null);

  const [reopenReason, setReopenReason] = useState('');
  const [reopenMgrEmail, setReopenMgrEmail] = useState('');
  const [reopenMgrPin, setReopenMgrPin] = useState('');
  const [reopening, setReopening] = useState(false);
  const [reopenError, setReopenError] = useState<string | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      setShift(await shiftsService.getCurrent());
    } catch (err) {
      setError(getApiError(err, 'Could not load your shift.').message);
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => { void load(); }, [load]);

  const handleOpen = async () => {
    const openingFloat = parseAmount(floatInput);
    if (openingFloat === null) {
      setError('Enter the cash you are starting the drawer with (0 or more).');
      return;
    }
    if (shopsInUse && (!currentShop || !counterId)) {
      setError('Choose the counter you are working at.');
      return;
    }
    setOpening(true);
    setError(null);
    try {
      await shiftsService.open(
        shopsInUse && currentShop
          ? { openingFloat, shopId: currentShop.shopId, counterId }
          : { openingFloat });
      setFloatInput('');
      setClosed(null);
      await load();
    } catch (err) {
      setError(getApiError(err, 'Could not open the shift.').message);
    } finally {
      setOpening(false);
    }
  };

  const handleClose = async () => {
    if (!shift) return;
    const countedCash = byNotes ? countTotal(noteCounts) : parseAmount(countedInput);
    if (countedCash === null) {
      setError('Enter the cash you counted in the drawer.');
      return;
    }
    const denominations = byNotes ? countLines(noteCounts) : undefined;
    if (needReason && !reason.trim()) {
      setError('Enter a reason for the difference.');
      return;
    }
    setClosing(true);
    setError(null);
    try {
      let varianceApprovalTokenId: string | undefined;
      if (needApproval) {
        if (!managerEmail.trim() || !managerPin.trim()) {
          setError('A manager must enter their email and PIN to approve this difference.');
          return;
        }
        const token = await shiftsService.requestVarianceToken(shift.shiftId, {
          managerEmail: managerEmail.trim(),
          pin: managerPin.trim(),
          countedCash,
          varianceReason: reason.trim() || undefined,
        });
        varianceApprovalTokenId = token.approvalTokenId;
      }
      const result = await shiftsService.close(shift.shiftId, {
        countedCash,
        varianceReason: reason.trim() || undefined,
        varianceApprovalTokenId,
        denominations: denominations && denominations.length > 0 ? denominations : undefined,
      });
      setClosed(result);
      setLastClosedShiftId(shift.shiftId);
      setShift(null);
      setCountedInput('');
      setNoteCounts({});
      setByNotes(false);
      setReason('');
      setNeedReason(false);
      setNeedApproval(false);
      setManagerEmail('');
      setManagerPin('');
    } catch (err) {
      const info = getApiError(err, 'Could not close the shift.');
      if (info.code === 'variance_reason_required') setNeedReason(true);
      if (info.code === 'variance_approval_required') { setNeedReason(true); setNeedApproval(true); }
      if (info.code === 'denominations_required') setByNotes(true);
      setError(info.message);
    } finally {
      setManagerPin('');
      setClosing(false);
    }
  };

  const handleCashMovement = async () => {
    if (!shift) return;
    const amount = parseAmount(cmAmount);
    if (amount === null || amount <= 0) {
      setCmError('Enter an amount greater than zero.');
      return;
    }
    if (cmReason === 'Other' && !cmDetail.trim()) {
      setCmError('Reason detail is required when reason is Other.');
      return;
    }
    setCmSubmitting(true);
    setCmError(null);
    setCmMessage(null);
    try {
      const res = await shiftsService.recordCashMovement(shift.shiftId, {
        type: cmType,
        reason: cmReason,
        amount,
        reasonDetail: cmDetail.trim() || undefined,
      });
      setCmMessage(`Recorded: ${res.type} ${inr(res.amount)} (${res.reason}).`);
      setCmAmount('');
      setCmDetail('');
    } catch (err) {
      setCmError(getApiError(err, 'Could not record the cash movement.').message);
    } finally {
      setCmSubmitting(false);
    }
  };

  const handleReopen = async () => {
    if (!lastClosedShiftId) return;
    if (!reopenReason.trim()) { setReopenError('Enter a reason for reopening.'); return; }
    if (!reopenMgrEmail.trim() || !reopenMgrPin.trim()) {
      setReopenError('A manager must enter their email and PIN to approve this.');
      return;
    }
    setReopening(true);
    setReopenError(null);
    try {
      const token = await shiftsService.requestReopenToken(lastClosedShiftId, {
        managerEmail: reopenMgrEmail.trim(),
        pin: reopenMgrPin.trim(),
        reason: reopenReason.trim(),
      });
      await shiftsService.reopen(lastClosedShiftId, {
        reason: reopenReason.trim(),
        reopenApprovalTokenId: token.approvalTokenId,
      });
      setLastClosedShiftId(null);
      setClosed(null);
      setReopenReason('');
      setReopenMgrEmail('');
      setReopenMgrPin('');
      await load();
    } catch (err) {
      setReopenError(getApiError(err, 'Could not reopen the shift.').message);
    } finally {
      setReopenMgrPin('');
      setReopening(false);
    }
  };

  return (
    <div style={{ padding: '24px' }}>
      <h2 style={{ color: 'var(--rs-neutral-900)', marginBottom: '16px' }}>My Shift</h2>

      {loading && <p style={{ color: 'var(--rs-neutral-600)' }}>Loading…</p>}

      {closed && (
        <div style={card} data-testid="shift-closed-summary">
          <h3 style={{ marginTop: 0, fontSize: '16px' }}>Shift closed</h3>
          <table style={{ fontSize: '14px', borderCollapse: 'collapse' }}>
            <tbody>
              <tr><td style={{ paddingRight: '24px' }}>Expected cash</td><td>{inr(closed.expectedCash)}</td></tr>
              <tr><td style={{ paddingRight: '24px' }}>Counted cash</td><td>{inr(closed.countedCash)}</td></tr>
              {closed.denominations && closed.denominations.length > 0 && (
                <tr><td style={{ paddingRight: '24px' }}>Notes and coins</td><td data-testid="closed-denominations">{closed.denominations.map(d => `₹${d.value} × ${d.count}`).join(', ')}</td></tr>
              )}
              <tr>
                <td style={{ paddingRight: '24px', fontWeight: 600 }}>Difference</td>
                <td style={{ fontWeight: 600, color: closed.variance === 0 ? 'var(--rs-neutral-900)' : 'var(--rs-danger)' }}>
                  {closed.variance > 0 ? '+' : ''}{inr(closed.variance)}{closed.variance < 0 ? ' short' : closed.variance > 0 ? ' over' : ''}
                </td>
              </tr>
            </tbody>
          </table>
        </div>
      )}

      {closed && lastClosedShiftId && (
        <div style={card} data-testid="shift-reopen-panel">
          <h3 style={{ marginTop: 0, fontSize: '16px' }}>Reopen this shift</h3>
          <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', marginTop: 0 }}>
            Made a mistake counting the drawer? A manager can approve reopening this shift.
          </p>
          <label style={label} htmlFor="reopen-reason">Reason</label>
          <input id="reopen-reason" style={input} value={reopenReason} maxLength={500}
                 onChange={(e) => setReopenReason(e.target.value)} />
          <label style={{ ...label, marginTop: '10px' }} htmlFor="reopen-mgr-email">Manager email</label>
          <input id="reopen-mgr-email" style={input} value={reopenMgrEmail} autoComplete="off"
                 onChange={(e) => setReopenMgrEmail(e.target.value)} />
          <label style={{ ...label, marginTop: '10px' }} htmlFor="reopen-mgr-pin">Manager PIN</label>
          <input id="reopen-mgr-pin" style={input} type="password" inputMode="numeric" autoComplete="off"
                 value={reopenMgrPin} onChange={(e) => setReopenMgrPin(e.target.value)} />
          <div style={{ marginTop: '14px' }}>
            <button style={primaryBtn} onClick={handleReopen} disabled={reopening}>
              {reopening ? 'Reopening…' : 'Reopen shift'}
            </button>
          </div>
          {reopenError && <div style={errorBox} role="alert">{reopenError}</div>}
        </div>
      )}

      {!loading && !shift && (
        <div style={card}>
          <h3 style={{ marginTop: 0, fontSize: '16px' }}>Open your shift</h3>
          <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', marginTop: 0 }}>
            Count the cash in the drawer before your first sale. You can't take or pay out cash until your shift is open.
          </p>
          {shopsInUse && (
            <div style={{ marginBottom: '12px' }} data-testid="shift-shop-counter">
              <div style={{ fontSize: '13px', marginBottom: '8px' }}>
                Shop: <strong>{currentShop ? `${currentShop.code} – ${currentShop.name}` : 'choose a shop at the top of the page'}</strong>
              </div>
              {currentShop && counters.length === 0 && (
                <div style={errorBox} role="alert">
                  This shop has no active counter. Ask the owner to add one in Shops &amp; Counters.
                </div>
              )}
              {counters.length > 0 && (
                <>
                  <label style={label} htmlFor="shift-counter">Counter</label>
                  <select
                    id="shift-counter"
                    style={input}
                    value={counterId}
                    onChange={(e) => setCounterInput(e.target.value)}
                  >
                    {counters.length > 1 && <option value="">Choose a counter…</option>}
                    {counters.map((c) => (
                      <option key={c.counterId} value={c.counterId}>{c.code} – {c.name}</option>
                    ))}
                  </select>
                </>
              )}
            </div>
          )}
          <label style={label} htmlFor="opening-float">Starting cash in drawer (₹)</label>
          <input
            id="opening-float"
            style={input}
            inputMode="decimal"
            value={floatInput}
            onChange={(e) => setFloatInput(e.target.value)}
            placeholder="e.g. 500"
          />
          <div style={{ marginTop: '14px' }}>
            <button style={primaryBtn} onClick={handleOpen} disabled={opening}>
              {opening ? 'Opening…' : 'Open shift'}
            </button>
          </div>
        </div>
      )}

      {!loading && shift && (
        <div style={card}>
          <h3 style={{ marginTop: 0, fontSize: '16px' }}>Shift open</h3>
          <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', marginTop: 0 }}>
            Opened {new Date(shift.openedAt).toLocaleString()} · Business day {shift.businessDate} · Starting cash {inr(shift.openingFloat)}
          </p>
          {shift.shopId && (
            <p style={{ fontSize: '13px' }} data-testid="shift-location">
              Shop <strong>{shift.shopName}</strong> · Counter <strong>{shift.counterName}</strong>
            </p>
          )}
          {!shift.shopId && shopsInUse && (
            <div style={errorBox} role="alert">
              This shift was opened before shops were set up, so bills cannot be posted in it. Close it and open a new shift at a shop and counter.
            </div>
          )}
          <p style={{ fontSize: '13px' }}>
            <Link to="/billing/pos">Go to POS Billing</Link>
          </p>

          <h4 style={{ fontSize: '14px', marginBottom: '8px' }}>Cash movement</h4>
          <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', marginTop: 0 }}>
            Record cash taken out of or added to the drawer outside a sale, refund or collection
            (for example a petty expense or a supplier payment made from the till).
          </p>
          <div style={{ display: 'flex', gap: '8px', marginBottom: '10px' }}>
            {(['PaidOut', 'PaidIn'] as const).map(t => (
              <button key={t} type="button" onClick={() => setCmType(t)} style={{
                padding: '6px 14px', borderRadius: '20px', fontSize: '13px', cursor: 'pointer',
                border: `1px solid ${cmType === t ? 'var(--rs-primary)' : 'var(--rs-neutral-300)'}`,
                background: cmType === t ? 'var(--rs-primary)' : 'var(--rs-white)',
                color: cmType === t ? 'var(--rs-white)' : 'var(--rs-neutral-900)',
              }}>
                {t === 'PaidOut' ? 'Paid out' : 'Paid in'}
              </button>
            ))}
          </div>
          <label style={label} htmlFor="cm-reason">Reason</label>
          <select id="cm-reason" style={input} value={cmReason}
                  onChange={(e) => setCmReason(e.target.value as CashMovementReason)}>
            <option value="FloatAdjustment">Float adjustment</option>
            <option value="MiscDeposit">Misc deposit</option>
            <option value="MiscWithdrawal">Misc withdrawal</option>
            <option value="SupplierPayment">Supplier payment</option>
            <option value="PettyExpense">Petty expense</option>
            <option value="Other">Other</option>
          </select>
          <label style={{ ...label, marginTop: '10px' }} htmlFor="cm-amount">Amount (₹)</label>
          <input id="cm-amount" style={input} inputMode="decimal" value={cmAmount}
                 onChange={(e) => setCmAmount(e.target.value)} />
          {cmReason === 'Other' && (
            <>
              <label style={{ ...label, marginTop: '10px' }} htmlFor="cm-detail">Detail (required for Other)</label>
              <input id="cm-detail" style={input} maxLength={500} value={cmDetail}
                     onChange={(e) => setCmDetail(e.target.value)} />
            </>
          )}
          <div style={{ marginTop: '12px' }}>
            <button style={primaryBtn} onClick={handleCashMovement} disabled={cmSubmitting}>
              {cmSubmitting ? 'Recording…' : 'Record movement'}
            </button>
          </div>
          {cmMessage && <p style={{ fontSize: '13px', color: 'var(--rs-success)', marginTop: '8px' }}>{cmMessage}</p>}
          {cmError && <div style={{ ...errorBox, marginTop: '8px' }} role="alert">{cmError}</div>}

          <h4 style={{ fontSize: '14px', marginBottom: '8px', marginTop: '20px' }}>Close shift</h4>
          <label style={label} htmlFor="counted-cash">Cash counted in drawer (₹)</label>
          <input
            id="counted-cash"
            style={input}
            inputMode="decimal"
            value={byNotes ? countTotal(noteCounts).toFixed(2) : countedInput}
            readOnly={byNotes}
            onChange={(e) => setCountedInput(e.target.value)}
          />
          <label style={{ fontSize: '13px', display: 'block', marginTop: '8px' }}>
            <input type="checkbox" checked={byNotes} onChange={(e) => setByNotes(e.target.checked)} /> Count note by note
          </label>
          {byNotes && <DenominationCount counts={noteCounts} onChange={setNoteCounts} />}

          {needReason && (
            <div style={{ marginTop: '12px' }}>
              <label style={label} htmlFor="variance-reason">Reason for the difference</label>
              <input id="variance-reason" style={input} value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} />
            </div>
          )}

          {needApproval && (
            <div style={{ marginTop: '12px', padding: '12px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)' }}>
              <p style={{ fontSize: '13px', marginTop: 0 }}>The difference is above the cashier limit. A manager must approve it.</p>
              <label style={label} htmlFor="mgr-email">Manager email</label>
              <input id="mgr-email" style={input} value={managerEmail} onChange={(e) => setManagerEmail(e.target.value)} autoComplete="off" />
              <label style={{ ...label, marginTop: '8px' }} htmlFor="mgr-pin">Manager PIN</label>
              <input id="mgr-pin" style={input} type="password" inputMode="numeric" value={managerPin} onChange={(e) => setManagerPin(e.target.value)} autoComplete="off" />
            </div>
          )}

          <div style={{ marginTop: '14px' }}>
            <button style={primaryBtn} onClick={handleClose} disabled={closing}>
              {closing ? 'Closing…' : 'Close shift'}
            </button>
          </div>
        </div>
      )}

      {error && <div style={errorBox} role="alert">{error}</div>}
    </div>
  );
}
