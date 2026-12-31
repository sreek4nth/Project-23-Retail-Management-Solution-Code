// C4 P0-6: tells the cashier on the till when they have no open shift, since the
// server refuses cash tenders without one. Non-cash sales still work.
// W2 slice 2a: once the group has shops, every bill needs a shift at a shop and
// counter, and the bill is recorded for the shift's shop (decided by the server).
// The banner shows where bills go and warns when that differs from the shop
// chosen at the top of the page.
import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { shiftsService } from '../../services/shifts/shiftsService';
import { useShop } from '../../shop/ShopContext';
import type { CurrentShift } from '../../types/shifts';

interface Props {
  // Bump to re-check (e.g. after the server refused a sale with no_open_shift).
  refreshKey?: number;
  /** P5d: one line for the counter's top bar (the design package's "Bills are recorded for …"), no box. */
  inline?: boolean;
}

const box = (warning: boolean): React.CSSProperties => ({
  marginBottom: '16px',
  padding: '12px 16px',
  borderRadius: 'var(--rs-radius)',
  border: warning ? '1px solid var(--rs-warning, #d97706)' : '1px solid var(--rs-neutral-300)',
  background: warning ? '#fffbeb' : 'var(--rs-white)',
  fontSize: '13px',
  display: 'flex',
  justifyContent: 'space-between',
  alignItems: 'center',
  gap: '12px',
});

export default function ShiftStatusBanner({ refreshKey = 0, inline = false }: Props) {
  const [state, setState] = useState<'unknown' | 'open' | 'none'>('unknown');
  const [shift, setShift] = useState<CurrentShift | null>(null);
  const { scope, currentShop } = useShop();
  const shopsInUse = (scope?.shops.length ?? 0) > 0;

  useEffect(() => {
    let cancelled = false;
    shiftsService
      .getCurrent()
      .then((s) => {
        if (cancelled) return;
        setShift(s);
        setState(s ? 'open' : 'none');
      })
      .catch(() => { if (!cancelled) setState('unknown'); });
    return () => { cancelled = true; };
  }, [refreshKey]);

  if (inline) {
    if (state === 'none') return <span role="status" className="ui-shift is-warning">Shift not open · <Link to="/shifts/mine">Open shift</Link></span>;
    if (state === 'open' && shift && shopsInUse && !shift.shopId) return <span role="status" className="ui-shift is-warning">Shift has no shop · <Link to="/shifts/mine">My shift</Link></span>;
    if (state === 'open' && shift?.shopId) {
      const otherShop = currentShop && currentShop.shopId !== shift.shopId;
      return (
        <span role="status" className={`ui-shift${otherShop ? ' is-warning' : ''}`} data-testid="shift-billing-location">
          Bills are recorded for <strong>{shift.shopName}</strong> · Counter <strong>{shift.counterName}</strong>
          {otherShop && <> (not the shop chosen at the top)</>}
        </span>
      );
    }
    return null;
  }

  if (state === 'none') {
    return (
      <div role="status" style={box(true)}>
        <span>
          {shopsInUse ? (
            <><strong>Your shift is not open.</strong> Open your shift at a shop and counter before billing.</>
          ) : (
            <><strong>Your shift is not open.</strong> Cash payments are blocked until you open your shift. UPI and card still work.</>
          )}
        </span>
        <Link to="/shifts/mine" style={{ fontWeight: 600 }}>Open shift</Link>
      </div>
    );
  }

  if (state === 'open' && shift && shopsInUse && !shift.shopId) {
    return (
      <div role="status" style={box(true)}>
        <span>
          <strong>Your shift has no shop.</strong> It was opened before shops were set up. Close it and open a new shift at a shop and counter.
        </span>
        <Link to="/shifts/mine" style={{ fontWeight: 600 }}>My shift</Link>
      </div>
    );
  }

  if (state === 'open' && shift?.shopId) {
    const otherShop = currentShop && currentShop.shopId !== shift.shopId;
    return (
      <div role="status" style={box(!!otherShop)} data-testid="shift-billing-location">
        <span>
          Bills are recorded for <strong>{shift.shopName}</strong> · Counter <strong>{shift.counterName}</strong>
          {otherShop && <> (your shift's shop, not the shop chosen at the top)</>}
        </span>
      </div>
    );
  }

  return null;
}
