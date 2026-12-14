// src/components/reports/ReportTable.tsx
// Phase 6 — Generic table for report rows. Supports optional column click sorting.
// Phase 10 UI/UX: colors switched to design tokens. Logic, sorting unchanged.

import { useState } from 'react';

export interface ReportColumn<T> {
  key:       keyof T | string;
  label:     string;
  align?:    'left' | 'right' | 'center';
  render?:   (row: T) => React.ReactNode;
  sortable?: boolean;
}

interface Props<T> {
  columns: ReportColumn<T>[];
  rows:    T[];
  rowKey:  (row: T) => string;
  emptyMessage?: string;
}

type SortDir = 'asc' | 'desc';

export default function ReportTable<T extends object>({
  columns, rows, rowKey, emptyMessage = 'No data for the selected period.',
}: Props<T>) {
  const [sortKey, setSortKey] = useState<string | null>(null);
  const [sortDir, setSortDir] = useState<SortDir>('desc');

  const handleSort = (key: string) => {
    if (sortKey === key) {
      setSortDir(d => d === 'asc' ? 'desc' : 'asc');
    } else {
      setSortKey(key);
      setSortDir('desc');
    }
  };

  const sorted = sortKey
    ? [...rows].sort((a, b) => {
        const av = (a as Record<string, unknown>)[sortKey];
        const bv = (b as Record<string, unknown>)[sortKey];
        if (av == null || bv == null) return 0;
        const cmp = av < bv ? -1 : av > bv ? 1 : 0;
        return sortDir === 'asc' ? cmp : -cmp;
      })
    : rows;

  const thStyle = (align: string, sortable: boolean, active: boolean): React.CSSProperties => ({
    padding: '10px 14px',
    textAlign: align as 'left' | 'right' | 'center',
    fontSize: '12px',
    fontWeight: 600,
    color: active ? 'var(--rs-primary)' : 'var(--rs-neutral-600)',
    background: 'var(--rs-neutral-100)',
    borderBottom: '1px solid var(--rs-neutral-300)',
    cursor: sortable ? 'pointer' : 'default',
    userSelect: 'none',
    whiteSpace: 'nowrap',
  });

  const tdStyle = (align: string): React.CSSProperties => ({
    padding: '10px 14px',
    textAlign: align as 'left' | 'right' | 'center',
    fontSize: '13px',
    color: 'var(--rs-neutral-900)',
    borderBottom: '1px solid var(--rs-neutral-300)',
  });

  return (
    <div style={{ overflowX: 'auto', borderRadius: 'var(--rs-radius)', border: '1px solid var(--rs-neutral-300)' }}>
      <table style={{ width: '100%', borderCollapse: 'collapse' }}>
        <thead>
          <tr>
            {columns.map(col => {
              const key = String(col.key);
              const active = sortKey === key;
              return (
                <th
                  key={key}
                  style={thStyle(col.align ?? 'left', col.sortable ?? false, active)}
                  onClick={() => col.sortable && handleSort(key)}
                >
                  {col.label}
                  {col.sortable && (
                    <span style={{ marginLeft: '4px', opacity: active ? 1 : 0.3 }}>
                      {active ? (sortDir === 'asc' ? '↑' : '↓') : '↕'}
                    </span>
                  )}
                </th>
              );
            })}
          </tr>
        </thead>
        <tbody>
          {sorted.length === 0 ? (
            <tr>
              <td colSpan={columns.length} style={{ padding: '32px 16px', textAlign: 'center',
                                                    color: 'var(--rs-neutral-600)', fontSize: '14px' }}>
                {emptyMessage}
              </td>
            </tr>
          ) : (
            sorted.map(row => (
              <tr key={rowKey(row)} style={{ background: 'var(--rs-white)' }}
                  onMouseEnter={e => (e.currentTarget.style.background = 'var(--rs-neutral-100)')}
                  onMouseLeave={e => (e.currentTarget.style.background = 'var(--rs-white)')}>
                {columns.map(col => {
                  const key = String(col.key);
                  const raw = (row as Record<string, unknown>)[key];
                  return (
                    <td key={key} style={tdStyle(col.align ?? 'left')}>
                      {col.render ? col.render(row) : String(raw ?? '—')}
                    </td>
                  );
                })}
              </tr>
            ))
          )}
        </tbody>
      </table>
    </div>
  );
}