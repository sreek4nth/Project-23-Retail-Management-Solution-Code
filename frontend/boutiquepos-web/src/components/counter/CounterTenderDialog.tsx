// W5.1-1 (POS-05, POS-15, POS-16): the payment dialog. Net payable, received, change and what is still due (or
// left on credit) stay in view. Alt+1 / Alt+2 / Alt+3 put the whole bill on cash / UPI / card (the reference or
// operator still has to be filled in); mixed payments use the payment rows. F9 completes the sale through the
// same checks as the button; the server checks the exact sums.
import PaymentCapturePanel from '../billing/PaymentCapturePanel';
import CounterDialog from './CounterDialog';
import PayableBar from './PayableBar';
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
      <PayableBar summary={summary} lines={p.lines} quantity={p.quantity} creditMode={p.creditMode} />
      <div style={{ display: 'flex', gap: '8px', margin: '10px 0' }}>
        {QUICK.map((q) => (
          <button key={q.mode} type="button" data-testid={`counter-quick-${q.mode}`} onClick={() => p.onChange(fullTender(q.mode, p.payable))}
            style={{ padding: '6px 12px', borderRadius: 'var(--rs-radius)', border: '1px solid var(--rs-neutral-300)', background: 'var(--rs-white)', color: 'var(--rs-neutral-900)', cursor: 'pointer', fontSize: '13px' }}>
            <kbd style={{ fontWeight: 700 }}>Alt+{q.key}</kbd> {q.label}
          </button>
        ))}
      </div>
      <PaymentCapturePanel grandTotal={p.payable} splits={p.splits} onChange={p.onChange} creditMode={p.creditMode} creditBlocked={p.creditBlocked} upiPayee={p.upiPayee} />
      {p.error && <p role="alert" style={{ color: 'var(--rs-danger)', fontSize: '12px' }}>{p.error}</p>}
      <div style={{ display: 'flex', justifyContent: 'flex-end', gap: '8px', marginTop: '12px' }}>
        <button type="button" onClick={p.onClose} style={{ padding: '8px 14px', borderRadius: 'var(--rs-radius)', border: '1px solid var(--rs-neutral-300)', background: 'var(--rs-white)', color: 'var(--rs-neutral-900)', cursor: 'pointer' }}>Back to bill (Esc)</button>
        <button type="button" data-testid="counter-tender-complete" disabled={!p.canComplete || p.completing} onClick={p.onComplete}
          style={{ padding: '8px 18px', borderRadius: 'var(--rs-radius)', border: 'none', background: p.canComplete && !p.completing ? 'var(--rs-success)' : 'var(--rs-neutral-300)', color: 'var(--rs-white)', fontWeight: 700, cursor: p.canComplete && !p.completing ? 'pointer' : 'not-allowed' }}>
          {p.completing ? 'Completing…' : `Complete sale (${p.completeKey})`}
        </button>
      </div>
    </CounterDialog>
  );
}
