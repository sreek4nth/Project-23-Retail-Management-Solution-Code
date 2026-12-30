// W5.1-1 (POS-05, POS-15, POS-16): the payment dialog. Net payable, received, change and what is still due (or
// left on credit) stay in view. Alt+1 / Alt+2 / Alt+3 put the whole bill on cash / UPI / card (the reference or
// operator still has to be filled in); mixed payments use the payment rows. F9 completes the sale through the
// same checks as the button; the server checks the exact sums.
import PaymentCapturePanel from '../billing/PaymentCapturePanel';
import CounterDialog from './CounterDialog';
import { fullTender, tenderSummary } from '../../services/billing/tenderSummary';
import type { PaymentMode, PaymentSplitEntry } from '../../types/billing';
import { eventToShortcut } from '../../hooks/useKeyboardShortcuts';

interface Props {
  payable: number;
  lines: number;
  quantity: number;
  splits: PaymentSplitEntry[];
  onChange: (splits: PaymentSplitEntry[]) => void;
  creditMode: boolean;
  creditBlocked: boolean;
  upiPayee: { vpa: string; name: string; qrDataUrl?: string | null } | null;
  canComplete: boolean;
  completing: boolean;
  completeKey: string;
  onComplete: () => void;
  onClose: () => void;
  error?: string | null;
}

const QUICK: { key: string; mode: PaymentMode; label: string }[] = [
  { key: '1', mode: 'Cash', label: 'All cash' },
  { key: '2', mode: 'UPI', label: 'All UPI' },
  { key: '3', mode: 'Card', label: 'All card' },
];

export default function CounterTenderDialog(p: Props) {
  const summary = tenderSummary(p.payable, p.splits, p.creditMode);
  return (
    <CounterDialog
      title="Payment"
      width="760px"
      testId="counter-tender-dialog"
      onClose={p.onClose}
      onKeyDown={(e) => {
        if (eventToShortcut(e.nativeEvent) === p.completeKey) {
          e.preventDefault();
          if (p.canComplete && !p.completing) p.onComplete();
          return;
        }
        if (e.altKey && !e.ctrlKey) {
          const q = QUICK.find((x) => x.key === e.key);
          if (q) { e.preventDefault(); p.onChange(fullTender(q.mode, p.payable)); }
        }
      }}
    >
      {/* P2 (productization): To pay and the change (or what is still due / on credit) large at the top, as in the
          design package; the figures below them keep their test ids. */}
      <div className="ui-pay-top" data-testid="counter-payable-bar">
        <div><span>To pay · {p.lines} {p.lines === 1 ? 'line' : 'lines'} · qty {p.quantity}</span><strong data-testid="counter-net-payable">₹{summary.payable.toFixed(2)}</strong></div>
        {p.creditMode
          ? <div className="is-credit" aria-live="polite"><span>On credit</span><strong data-testid="counter-on-credit">₹{summary.onCredit.toFixed(2)}</strong></div>
          : summary.change > 0
            ? <div className="is-back" aria-live="polite"><span>Change to give</span><strong>₹{summary.change.toFixed(2)}</strong></div>
            : <div className={summary.due > 0 ? 'is-due' : ''} aria-live="polite"><span>Still due</span><strong data-testid="counter-due">₹{summary.due.toFixed(2)}</strong></div>}
      </div>
      <dl className="ui-pay-figures">
        <dt>Received</dt><dd data-testid="counter-received">₹{summary.received.toFixed(2)}</dd>
        <dt>Change</dt><dd data-testid="counter-change">₹{summary.change.toFixed(2)}</dd>
      </dl>
      <div className="ui-pay-quick">
        {QUICK.map((q) => (
          <button key={q.mode} type="button" className="rms-button" data-testid={`counter-quick-${q.mode}`} onClick={() => p.onChange(fullTender(q.mode, p.payable))}>
            <kbd>Alt+{q.key}</kbd> {q.label}
          </button>
        ))}
      </div>
      <PaymentCapturePanel grandTotal={p.payable} splits={p.splits} onChange={p.onChange} creditMode={p.creditMode} creditBlocked={p.creditBlocked} upiPayee={p.upiPayee} />
      {p.error && <p role="alert" className="rms-error">{p.error}</p>}
      <div className="rms-window-keys">
        <button type="button" className="rms-button rms-button-primary" data-testid="counter-tender-complete" disabled={!p.canComplete || p.completing} onClick={p.onComplete}>
          {p.completing ? 'Completing…' : <>Complete sale <kbd>{p.completeKey}</kbd></>}
        </button>
        <button type="button" className="rms-button" onClick={p.onClose}>Back to bill (Esc)</button>
        <span className="rms-muted">UPI and card are written down here, not checked with the bank.</span>
      </div>
    </CounterDialog>
  );
}
