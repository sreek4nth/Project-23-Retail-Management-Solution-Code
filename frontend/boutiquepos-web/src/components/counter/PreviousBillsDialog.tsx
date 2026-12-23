// W5.1-1 (POS-12, POS-13): previous bills of this counter (this browser session) and any bill by its number.
// Up / Down choose a bill; P reprints it (the print page records the reprint and asks for the reason when the
// setting says so); R starts its return; Enter opens the GST invoice. A return or invoice opens only when no
// bill is open at the counter, so nothing at the counter is lost.
import { useState } from 'react';
import CounterDialog from './CounterDialog';
import type { CounterBill } from '../../services/billing/counterBills';

interface Props {
  bills: CounterBill[];
  billOpen: boolean;
  onReprint: (saleId: string) => void;
  onReturn: (saleId: string) => void;
  onOpenInvoice: (saleId: string) => void;
  onFindInvoice: (invoiceNumber: string) => Promise<string | null>; // error text or null
  onClose: () => void;
}

export default function PreviousBillsDialog({ bills, billOpen, onReprint, onReturn, onOpenInvoice, onFindInvoice, onClose }: Props) {
  const [active, setActive] = useState(0);
  const [number, setNumber] = useState('');
  const [note, setNote] = useState<string | null>(null);
  const [finding, setFinding] = useState(false);
  const current = bills[Math.min(active, bills.length - 1)];
  const leaveBlocked = 'Hold or clear the open bill first, then open the return or invoice.';

  const act = (kind: 'reprint' | 'return' | 'invoice', saleId: string) => {
    if (kind === 'reprint') { onReprint(saleId); return; }
    if (billOpen) { setNote(leaveBlocked); return; }
    if (kind === 'return') onReturn(saleId); else onOpenInvoice(saleId);
  };

  return (
    <CounterDialog
      title="Previous bills"
      testId="counter-previous-bills"
      onClose={onClose}
      onKeyDown={(e) => {
        const inBox = (e.target as HTMLElement).tagName === 'INPUT';
        if (inBox) return;
        if (e.key === 'ArrowDown') { e.preventDefault(); setActive((i) => Math.min(i + 1, Math.max(0, bills.length - 1))); }
        else if (e.key === 'ArrowUp') { e.preventDefault(); setActive((i) => Math.max(i - 1, 0)); }
        else if (current && (e.key === 'p' || e.key === 'P')) { e.preventDefault(); act('reprint', current.saleId); }
        else if (current && (e.key === 'r' || e.key === 'R')) { e.preventDefault(); act('return', current.saleId); }
        else if (current && e.key === 'Enter') { e.preventDefault(); act('invoice', current.saleId); }
      }}
    >
      <form
        onSubmit={async (e) => {
          e.preventDefault();
          if (!number.trim()) return;
          if (billOpen) { setNote(leaveBlocked); return; }
          setFinding(true);
          setNote(await onFindInvoice(number.trim()));
          setFinding(false);
        }}
        style={{ display: 'flex', gap: '8px', marginBottom: '10px' }}
      >
        <input aria-label="Invoice number for a return" placeholder="Invoice number (e.g. INV/26-27/0004), Enter = return"
          value={number} onChange={(e) => setNumber(e.target.value)} style={{ flex: 1, padding: '6px 8px', fontSize: '13px' }} />
        <button type="submit" disabled={finding} style={{ padding: '6px 12px' }}>{finding ? 'Finding…' : 'Return'}</button>
      </form>
      {note && <p role="alert" data-testid="counter-previous-note" style={{ color: 'var(--rs-danger)', fontSize: '12px' }}>{note}</p>}
      <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', margin: '0 0 6px' }}>
        Bills completed at this counter in this browser session. <kbd>↑</kbd>/<kbd>↓</kbd> choose · <kbd>P</kbd> reprint · <kbd>R</kbd> return · <kbd>Enter</kbd> invoice. Click the list first to use the keys.
      </p>
      {bills.length === 0 ? (
        <p style={{ fontSize: '13px' }}>No bills yet in this session. Use the invoice number above.</p>
      ) : (
        <div role="listbox" tabIndex={0} data-autofocus aria-label="Previous bills" data-testid="counter-previous-list" style={{ outline: 'none' }}>
          {bills.map((b, i) => (
            <div key={b.saleId} role="option" aria-selected={i === active} onClick={() => setActive(i)}
              style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', padding: '6px 8px', borderBottom: '1px solid var(--rs-neutral-300)', background: i === active ? 'var(--rs-primary-tint, #e0f2fe)' : undefined, fontSize: '13px' }}>
              <span><strong>{b.invoiceNumber}</strong> · ₹{b.grandTotal.toFixed(2)} · {new Date(b.at).toLocaleTimeString()}</span>
              <span style={{ display: 'flex', gap: '6px' }}>
                <button type="button" onClick={() => act('reprint', b.saleId)}>Reprint</button>
                <button type="button" onClick={() => act('return', b.saleId)}>Return</button>
                <button type="button" onClick={() => act('invoice', b.saleId)}>Invoice</button>
              </span>
            </div>
          ))}
        </div>
      )}
    </CounterDialog>
  );
}
