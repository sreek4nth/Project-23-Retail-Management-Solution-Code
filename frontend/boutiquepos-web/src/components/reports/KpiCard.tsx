// src/components/reports/KpiCard.tsx
// Phase 10 — updated to use BoutiquePOS design tokens instead of hardcoded
// colors, and to optionally show a small trend sparkline + delta.
// All original props still work exactly as before — nothing that already
// uses KpiCard needs to change. `trend` and `delta` are new, optional.

interface Props {
  title: string;
  value?: string | number;
  subValue?: string;
  prefix?: string;
  accent?: string; // left-border colour — unchanged behavior
  note?: string; // shown when value is undefined
  trend?: number[]; // NEW, optional — small series of recent values for a sparkline
  delta?: number; // NEW, optional — % change vs previous period, e.g. 12.4 or -3.2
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
}: Props) {
  return (
    <div
      style={{
        background: 'var(--rs-white)',
        padding: 'var(--rs-space-6)',
        borderRadius: 'var(--rs-radius)',
        boxShadow: 'var(--rs-shadow-card)',
        border: '1px solid var(--rs-neutral-300)',
        borderLeft: `4px solid ${accent}`,
      }}
    >
      <div
        style={{
          fontSize: '12px',
          fontWeight: 600,
          color: 'var(--rs-neutral-600)',
          textTransform: 'uppercase',
          letterSpacing: '0.04em',
          marginBottom: 'var(--rs-space-3)',
        }}
      >
        {title}
      </div>

      {value !== undefined ? (
        <>
          <div style={{ display: 'flex', alignItems: 'baseline', gap: 'var(--rs-space-2)' }}>
            <div style={{ fontSize: '28px', fontWeight: 700, color: 'var(--rs-neutral-900)' }}>
              {prefix}
              {typeof value === 'number'
                ? value.toLocaleString('en-IN', { minimumFractionDigits: 0 })
                : value}
            </div>
            {delta !== undefined && (
              <span
                style={{
                  fontSize: '12px',
                  fontWeight: 600,
                  color: delta >= 0 ? 'var(--rs-success)' : 'var(--rs-danger)',
                }}
              >
                {delta >= 0 ? '▲' : '▼'} {Math.abs(delta).toFixed(1)}%
              </span>
            )}
          </div>

          {subValue && (
            <div style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', marginTop: 'var(--rs-space-1)' }}>
              {subValue}
            </div>
          )}

          {trend && trend.length > 1 && <Sparkline data={trend} color={accent} />}
        </>
      ) : (
        <div style={{ fontSize: '13px', color: 'var(--rs-neutral-600)' }}>{note ?? '—'}</div>
      )}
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