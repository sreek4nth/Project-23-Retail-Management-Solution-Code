// src/pages/inventory/InventoryValuationPage.tsx
// Phase 10 UI/UX: colors switched to design tokens.
// Phase 10.1 Responsive Review: table wrapped in horizontal-scroll container,
// headers and cells set to nowrap so content doesn't wrap onto multiple lines
// at narrow (tablet-portrait) widths. Logic unchanged.

import { useEffect, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { inventoryService } from '../../services/inventory/inventoryService';
import type { InventoryValuation } from '../../types/inventory';

export default function InventoryValuationPage() {
  const navigate = useNavigate();
  const [data, setData] = useState<InventoryValuation | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [search, setSearch] = useState('');

  useEffect(() => {
    inventoryService.getValuation()
      .then(setData)
      .catch(() => setError('Failed to load valuation.'))
      .finally(() => setLoading(false));
  }, []);

  const filteredLines = (data?.lineItems ?? []).filter(l =>
    l.productName.toLowerCase().includes(search.toLowerCase()) ||
    l.sku.toLowerCase().includes(search.toLowerCase())
  );

  const summaryCard = (label: string, value: string, accent: string) => (
    <div style={{ background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: '20px', borderLeft: `4px solid ${accent}` }}>
      <p style={{ fontSize: '11px', fontWeight: '600', color: 'var(--rs-neutral-600)', textTransform: 'uppercase', margin: '0 0 8px 0' }}>{label}</p>
      <p style={{ fontSize: '24px', fontWeight: 'bold', color: 'var(--rs-neutral-900)', margin: 0 }}>{value}</p>
    </div>
  );

  const thStyle: React.CSSProperties = {
    padding: '12px 16px', fontWeight: '600', color: 'var(--rs-neutral-600)', fontSize: '12px', whiteSpace: 'nowrap',
  };
  const tdStyle: React.CSSProperties = { padding: '12px 16px', whiteSpace: 'nowrap' };

  return (
    <div style={{ padding: '32px', maxWidth: '1100px' }}>
      <button onClick={() => navigate('/inventory')} style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', background: 'none', border: 'none', cursor: 'pointer', padding: 0, marginBottom: '16px' }}>← Back to inventory</button>
      <h2 style={{ fontSize: '22px', fontWeight: '600', color: 'var(--rs-neutral-900)', margin: '0 0 6px 0' }}>Inventory Valuation</h2>
      {/* C4 final run (B.12): this older screen multiplies quantity by the product's catalog
          cost price; the accounting valuation (weighted-average cost, ADR-006) is the owner
          report Reports -> Inventory Valuation. */}
      <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: '0 0 24px 0' }}>
        Quick view at the catalog cost price set on each product. For the accounting valuation at
        weighted-average cost (owner), see Reports → Inventory Valuation.
      </p>

      {error && <div style={{ background: 'var(--rs-danger-bg)', border: '1px solid var(--rs-danger)', borderRadius: 'var(--rs-radius)', padding: '12px 16px', color: 'var(--rs-danger)', marginBottom: '16px' }}>{error}</div>}

      {loading ? (
        <p style={{ color: 'var(--rs-neutral-600)' }}>Loading valuation...</p>
      ) : (
        <>
          {/* Summary cards */}
          <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr 1fr', gap: '16px', marginBottom: '24px' }}>
            {summaryCard('Total inventory value', `₹${(data?.totalInventoryValue ?? 0).toLocaleString('en-IN', { minimumFractionDigits: 2 })}`, 'var(--rs-primary)')}
            {summaryCard('Total SKUs with stock', String(data?.totalSkus ?? 0), 'var(--rs-success)')}
            {summaryCard('Total units on hand', (data?.totalUnits ?? 0).toLocaleString(), 'var(--rs-warning)')}
          </div>

          {/* Search */}
          <input
            type="text"
            placeholder="Search by product or SKU..."
            value={search}
            onChange={e => setSearch(e.target.value)}
            style={{ width: '300px', padding: '8px 12px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', fontSize: '14px', marginBottom: '16px', outline: 'none', background: 'var(--rs-white)', color: 'var(--rs-neutral-900)' }}
          />

          {/* Table */}
          {filteredLines.length === 0 ? (
            <p style={{ color: 'var(--rs-neutral-600)' }}>{search ? 'No variants match your search.' : 'No inventory data to display.'}</p>
          ) : (
            <div style={{ background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', overflow: 'hidden' }}>
              {/* Scrolls horizontally on narrow viewports instead of wrapping columns */}
              <div style={{ overflowX: 'auto' }}>
                <table style={{ width: '100%', minWidth: '760px', borderCollapse: 'collapse', fontSize: '14px' }}>
                  <thead>
                    <tr style={{ background: 'var(--rs-neutral-100)', borderBottom: '1px solid var(--rs-neutral-300)' }}>
                      {['Product', 'SKU', 'Variant', 'Qty on hand', 'Cost price', 'Line value', '% of total'].map((h, i) => (
                        <th key={h} style={{ ...thStyle, textAlign: i >= 3 ? 'right' : 'left' }}>{h}</th>
                      ))}
                    </tr>
                  </thead>
                  <tbody>
                    {filteredLines.map(line => (
                      <tr key={line.productVariantId} style={{ borderBottom: '1px solid var(--rs-neutral-300)' }}>
                        <td style={{ ...tdStyle, fontWeight: '500', color: 'var(--rs-neutral-900)' }}>{line.productName}</td>
                        <td style={{ ...tdStyle, color: 'var(--rs-neutral-600)', fontFamily: 'monospace', fontSize: '12px' }}>{line.sku}</td>
                        <td style={{ ...tdStyle, color: 'var(--rs-neutral-600)' }}>{[line.size, line.color].filter(Boolean).join(' / ') || '—'}</td>
                        <td style={{ ...tdStyle, textAlign: 'right', color: 'var(--rs-neutral-900)' }}>{line.quantityOnHand}</td>
                        <td style={{ ...tdStyle, textAlign: 'right', color: 'var(--rs-neutral-600)' }}>₹{line.costPrice.toLocaleString('en-IN', { minimumFractionDigits: 2 })}</td>
                        <td style={{ ...tdStyle, textAlign: 'right', fontWeight: '600', color: 'var(--rs-neutral-900)' }}>₹{line.lineValue.toLocaleString('en-IN', { minimumFractionDigits: 2 })}</td>
                        <td style={{ ...tdStyle, textAlign: 'right', color: 'var(--rs-neutral-600)' }}>
                          {data && data.totalInventoryValue > 0 ? ((line.lineValue / data.totalInventoryValue) * 100).toFixed(1) + '%' : '—'}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
              <div style={{ padding: '12px 16px', borderTop: '1px solid var(--rs-neutral-300)', display: 'flex', justifyContent: 'space-between', fontSize: '12px', color: 'var(--rs-neutral-600)' }}>
                <span>{filteredLines.length} variants</span>
                <span style={{ fontWeight: '600', color: 'var(--rs-neutral-900)' }}>
                  ₹{filteredLines.reduce((s, l) => s + l.lineValue, 0).toLocaleString('en-IN', { minimumFractionDigits: 2 })}
                </span>
              </div>
            </div>
          )}
        </>
      )}
    </div>
  );
}