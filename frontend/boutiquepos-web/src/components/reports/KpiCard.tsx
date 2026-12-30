// src/components/reports/KpiCard.tsx
// Phase 10 — updated to use BoutiquePOS design tokens instead of hardcoded
// colors, and to optionally show a small trend sparkline + delta.
// All original props still work exactly as before — nothing that already
// uses KpiCard needs to change. `trend` and `delta` are new, optional.

import { Link } from 'react-router-dom';

// P4 (productization): the card in the design package's look (white panel, small title, large figure), rebuilt
// here. Same props as before; `to` (optional) adds an "Open" link to the page behind the figure. `accent` is kept
// for callers and only colours the sparkline now.
interface Props {
  title: string;
  value?: string | number;
  subValue?: string;
  prefix?: string;
  accent?: string;
  note?: string; // shown when value is undefined
  trend?: number[]; // optional — small series of recent values for a sparkline
  delta?: number; // optional — % change vs previous period, e.g. 12.4 or -3.2
  to?: string; // optional — the page behind the figure
}

export default function KpiCard({
  title,
  value,
  subValue,
  prefix = '',
  accent = 'var(--rs-primary)',
  note,
  trend,
  delta,
  to,
}: Props) {
  return (
    <div className="ui-panel ui-kpi">
      <span>{title}</span>
      {value !== undefined ? (
        <>
          <div style={{ display: 'flex', alignItems: 'baseline', gap: 'var(--rs-space-2)' }}>
            <strong>
              {prefix}
              {typeof value === 'number' ? value.toLocaleString('en-IN', { minimumFractionDigits: 0 }) : value}
            </strong>
            {delta !== undefined && (
              <span style={{ fontSize: '12px', fontWeight: 600, color: delta >= 0 ? 'var(--rs-success)' : 'var(--rs-danger)' }}>
                {delta >= 0 ? '▲' : '▼'} {Math.abs(delta).toFixed(1)}%
              </span>
            )}
          </div>
          {subValue && <small>{subValue}</small>}
          {trend && trend.length > 1 && <Sparkline data={trend} color={accent} />}
        </>
      ) : (
        <small>{note ?? '—'}</small>
      )}
      {to && <Link to={to}>Open →</Link>}
    </div>
  );
}

/** Minimal inline SVG sparkline — no charting library needed. */
function Sparkline({ data, color }: { data: number[]; color: string }) {
  const width = 120;
  const height = 28;
  const max = Math.max(...data);
  const min = Math.min(...data);
  const range = max - min || 1;

  const points = data
    .map((v, i) => {
      const x = (i / (data.length - 1)) * width;
      const y = height - ((v - min) / range) * height;
      return `${x},${y}`;
    })
    .join(' ');

  return (
    <svg
      width={width}
      height={height}
      viewBox={`0 0 ${width} ${height}`}
      style={{ marginTop: 'var(--rs-space-3)', display: 'block' }}
    >
      <polyline points={points} fill="none" stroke={color} strokeWidth={2} strokeLinecap="round" strokeLinejoin="round" />
    </svg>
  );
}