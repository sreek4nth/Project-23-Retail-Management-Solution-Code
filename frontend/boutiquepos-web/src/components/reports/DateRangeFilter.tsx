// src/components/reports/DateRangeFilter.tsx
// Phase 6 — Shared date-range input used by Sales, Product, and Customer Analytics pages.
// Phase 10 UI/UX: colors switched to design tokens. Logic unchanged.
// fromDate defaults to first day of current month; toDate defaults to today.

import { useState } from 'react';

interface Props {
  onApply: (fromDate: string, toDate: string) => void;
  loading?: boolean;
}

function todayStr(): string {
  return new Date().toISOString().slice(0, 10);
}

function monthStartStr(): string {
  const d = new Date();
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-01`;
}

export default function DateRangeFilter({ onApply, loading }: Props) {
  const [from, setFrom] = useState(monthStartStr());
  const [to,   setTo  ] = useState(todayStr());
  const [err,  setErr ] = useState('');

  const handleApply = () => {
    if (!from || !to) { setErr('Both dates are required.'); return; }
    if (from > to)    { setErr('From date must not be after To date.'); return; }
    setErr('');
    onApply(from, to);
  };

  const inputStyle: React.CSSProperties = {
    border: '1px solid var(--rs-neutral-300)',
    borderRadius: 'var(--rs-radius)',
    padding: '8px 12px',
    fontSize: '14px',
    color: 'var(--rs-neutral-900)',
    background: 'var(--rs-white)',
    outline: 'none',
  };

  const btnStyle: React.CSSProperties = {
    background: loading ? 'var(--rs-neutral-300)' : 'var(--rs-primary)',
    color: 'var(--rs-white)',
    border: 'none',
    borderRadius: 'var(--rs-radius)',
    padding: '8px 20px',
    fontSize: '14px',
    fontWeight: '500',
    cursor: loading ? 'not-allowed' : 'pointer',
  };

  return (
    <div style={{ display: 'flex', alignItems: 'center', gap: '12px', flexWrap: 'wrap', marginBottom: '24px' }}>
      <div style={{ display: 'flex', alignItems: 'center', gap: '8px' }}>
        <label style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', whiteSpace: 'nowrap' }}>From</label>
        <input type="date" value={from} onChange={e => setFrom(e.target.value)} style={inputStyle} />
      </div>
      <div style={{ display: 'flex', alignItems: 'center', gap: '8px' }}>
        <label style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', whiteSpace: 'nowrap' }}>To</label>
        <input type="date" value={to} onChange={e => setTo(e.target.value)} style={inputStyle} />
      </div>
      <button onClick={handleApply} disabled={loading} style={btnStyle}>
        {loading ? 'Loading…' : 'Apply'}
      </button>
      {err && <span style={{ fontSize: '13px', color: 'var(--rs-danger)' }}>{err}</span>}
    </div>
  );
}