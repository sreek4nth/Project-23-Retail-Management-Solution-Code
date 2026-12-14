// C4 P0-6: tells the cashier on the till when they have no open shift, since the
// server refuses cash tenders without one. Non-cash sales still work.
import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { shiftsService } from '../../services/shifts/shiftsService';

interface Props {
  // Bump to re-check (e.g. after the server refused a sale with no_open_shift).
  refreshKey?: number;
}

export default function ShiftStatusBanner({ refreshKey = 0 }: Props) {
  const [state, setState] = useState<'unknown' | 'open' | 'none'>('unknown');

  useEffect(() => {
    let cancelled = false;
    shiftsService
      .getCurrent()
      .then((s) => { if (!cancelled) setState(s ? 'open' : 'none'); })
      .catch(() => { if (!cancelled) setState('unknown'); });
    return () => { cancelled = true; };
  }, [refreshKey]);

  if (state !== 'none') return null;

  return (
    <div
      role="status"
      style={{
        marginBottom: '16px',
        padding: '12px 16px',
        borderRadius: 'var(--rs-radius)',
        border: '1px solid var(--rs-warning, #d97706)',
        background: '#fffbeb',
        fontSize: '13px',
        display: 'flex',
        justifyContent: 'space-between',
        alignItems: 'center',
      }}
    >
      <span>
        <strong>Your shift is not open.</strong> Cash payments are blocked until you open your shift. UPI and card still work.
      </span>
      <Link to="/shifts/mine" style={{ fontWeight: 600 }}>Open shift</Link>
    </div>
  );
}
