// src/pages/reports/InventoryReportsPage.tsx
// Phase 6 — Module 6.3: Hub for all inventory report views.
// Links to existing Phase 2 pages (current stock, low stock, valuation)
// and the new stock movement summary page.
// Phase 10 UI/UX: colors switched to design tokens. Logic unchanged.

import { useNavigate } from 'react-router-dom';

interface ReportCard {
  title:       string;
  description: string;
  path:        string;
  accent:      string;
  badge?:      string;
}

const REPORTS: ReportCard[] = [
  {
    title:       'Current Stock',
    description: 'Live quantity-on-hand for every variant across all products.',
    path:        '/inventory/current-stock',
    accent:      'var(--rs-success)',
  },
  {
    title:       'Low Stock Alerts',
    description: 'Variants that have fallen at or below their configured threshold.',
    path:        '/inventory/low-stock',
    accent:      'var(--rs-warning)',
  },
  {
    title:       'Inventory Valuation',
    description: 'Total stock value at cost price, broken down by variant.',
    path:        '/inventory/valuation',
    accent:      'var(--rs-info)',
  },
  {
    title:       'Stock Movement Summary',
    description: 'Per-variant audit of stock-in, adjustments, sales deductions, and return reversals.',
    path:        '/reports/inventory/stock-movement',
    accent:      'var(--rs-accent)',
    badge:       'New',
  },
];

export default function InventoryReportsPage() {
  const navigate = useNavigate();

  const cardStyle = (accent: string): React.CSSProperties => ({
    background:   'var(--rs-white)',
    border:       '1px solid var(--rs-neutral-300)',
    borderLeft:   `4px solid ${accent}`,
    borderRadius: 'var(--rs-radius)',
    padding:      '20px 24px',
    cursor:       'pointer',
    transition:   'box-shadow 0.15s',
  });

  return (
    <div style={{ padding: '32px', maxWidth: '900px' }}>
      <h2 style={{ fontSize: '22px', fontWeight: 700, color: 'var(--rs-neutral-900)', margin: '0 0 6px 0' }}>
        Inventory Reports
      </h2>
      <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: '0 0 32px 0' }}>
        Select a report to view. All reports show data for your store only.
      </p>

      <div style={{ display: 'grid', gap: '16px', gridTemplateColumns: 'repeat(auto-fill, minmax(280px, 1fr))' }}>
        {REPORTS.map(r => (
          <div
            key={r.path}
            style={cardStyle(r.accent)}
            onClick={() => navigate(r.path)}
            onMouseEnter={e => (e.currentTarget.style.boxShadow = '0 4px 12px rgba(0,0,0,0.08)')}
            onMouseLeave={e => (e.currentTarget.style.boxShadow = 'none')}
          >
            <div style={{ display: 'flex', alignItems: 'center', gap: '10px', marginBottom: '8px' }}>
              <span style={{ fontSize: '15px', fontWeight: 600, color: 'var(--rs-neutral-900)' }}>{r.title}</span>
              {r.badge && (
                <span style={{
                  background: 'var(--rs-primary-tint)', color: 'var(--rs-primary)', fontSize: '11px',
                  fontWeight: 600, padding: '2px 8px', borderRadius: '99px',
                }}>
                  {r.badge}
                </span>
              )}
            </div>
            <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: 0, lineHeight: 1.5 }}>
              {r.description}
            </p>
          </div>
        ))}
      </div>
    </div>
  );
}