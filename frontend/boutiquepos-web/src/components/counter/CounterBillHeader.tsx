import { useEffect, useState } from 'react';

// ENH-16 / REQ-08 (client meeting 29 Dec, 37:15-38:36): the counter shows today's date and the time, the number
// the bill will get, and the last saved bill. The next number is an expectation: the bill gets its real number when
// it is saved (another counter may save first), so it is marked "next", never shown as final.
export interface LastSavedBill {
  invoiceNumber: string;
  at: Date;
  grandTotal: number;
}

const dateTimeText = (d: Date) =>
  `${d.toLocaleDateString('en-IN', { weekday: 'short' })} ${d.getDate()} ${d.toLocaleDateString('en-IN', { month: 'short' })} ${d.getFullYear()}`
  + ` · ${d.toLocaleTimeString('en-IN', { hour: 'numeric', minute: '2-digit' })}`;
const timeText = (d: Date) => d.toLocaleTimeString('en-IN', { hour: 'numeric', minute: '2-digit' });

export default function CounterBillHeader({ nextNumber, lastSaved, now: nowProp }: {
  nextNumber: string | null;
  lastSaved: LastSavedBill | null;
  now?: Date; // tests only
}) {
  const [tick, setTick] = useState(() => new Date());
  useEffect(() => {
    if (nowProp) return undefined;
    const id = window.setInterval(() => setTick(new Date()), 15000);
    return () => window.clearInterval(id);
  }, [nowProp]);
  const now = nowProp ?? tick;

  return (
    <div className="rms-bill-head" data-testid="counter-bill-head">
      <span className="rms-muted">Bill no.</span>
      <span>
        <strong data-testid="counter-next-number">{nextNumber ?? '—'}</strong>
        {nextNumber && <span className="rms-bill-tag is-next" title="The bill gets its real number when it is saved">NEXT</span>}
      </span>
      <span className="rms-muted">Date</span>
      <strong data-testid="counter-now">{dateTimeText(now)}</strong>
      {lastSaved && (
        <>
          <span className="rms-muted">Last bill</span>
          <span data-testid="counter-last-bill">
            <strong>{lastSaved.invoiceNumber}</strong>
            <span className="rms-bill-tag is-saved">SAVED</span>
            <span className="rms-muted"> {timeText(lastSaved.at)} · ₹{lastSaved.grandTotal.toFixed(2)}</span>
          </span>
        </>
      )}
    </div>
  );
}
