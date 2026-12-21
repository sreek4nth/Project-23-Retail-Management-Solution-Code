// src/pages/inventory/CurrentStockPage.tsx
// Phase 10.1 Responsive Review: table wrapped in horizontal-scroll container and
// header/cell text set to nowrap, so narrow (tablet-portrait) viewports scroll
// sideways instead of wrapping column headers onto multiple lines. Logic unchanged.

import { useEffect, useState } from 'react';
import { costText, COST_HIDDEN } from '../../services/catalog/costText';
import { useNavigate } from 'react-router-dom';
import { inventoryService } from '../../services/inventory/inventoryService';
import type { CurrentStockItem } from '../../types/inventory';

export default function CurrentStockPage() {
  const navigate = useNavigate();
  const [items, setItems] = useState<CurrentStockItem[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [search, setSearch] = useState('');

  useEffect(() => {
    inventoryService
      .getCurrentStock()
      .then(setItems)
      .catch(() => setError('Failed to load current stock.'))
      .finally(() => setLoading(false));
  }, []);

  const filtered = items.filter(
    (i) =>
      i.productName.toLowerCase().includes(search.toLowerCase()) ||
      i.sku.toLowerCase().includes(search.toLowerCase()),
  );

  // W2 slice 3: the server leaves cost out for users who may not see it.
  const costHidden = filtered.some((i) => i.inventoryValue == null);
  const totalValue = filtered.reduce((sum, i) => sum + (i.inventoryValue ?? 0), 0);
  const totalUnits = filtered.reduce((sum, i) => sum + i.quantityOnHand, 0);

  const thStyle: React.CSSProperties = {
    padding: '12px 16px', color: 'var(--rs-neutral-600)', fontWeight: 500, whiteSpace: 'nowrap',
  };
  const tdStyle: React.CSSProperties = { padding: '12px 16px', whiteSpace: 'nowrap' };

  return (
    <div style={{ padding: '24px', maxWidth: '1150px', margin: '0 auto' }}>
      <button
        onClick={() => navigate('/inventory')}
        style={{ background: 'none', border: 'none', color: 'var(--rs-neutral-600)', fontSize: '13px', cursor: 'pointer', marginBottom: '16px', padding: 0 }}
      >
        ← Back to inventory
      </button>

      <div style={{
        background: 'var(--rs-white)',
        borderRadius: 'var(--rs-radius)',
        padding: '20px 24px',
        marginBottom: '20px',
        border: '1px solid var(--rs-neutral-300)',
        display: 'flex',
        alignItems: 'center',
        justifyContent: 'space-between'
      }}>
        <h1 style={{ fontSize: '20px', fontWeight: '600', color: 'var(--rs-neutral-900)', margin: 0 }}>Current Stock</h1>
        <button
          onClick={() => navigate('/inventory/stock-entry')}
          style={{
            background: 'var(--rs-primary)',
            color: 'var(--rs-white)',
            border: 'none',
            padding: '8px 16px',
            borderRadius: 'var(--rs-radius)',
            fontSize: '13px',
            fontWeight: '500',
            cursor: 'pointer'
          }}
        >
          + Add stock
        </button>
      </div>

      {error && (
        <div style={{
          background: 'var(--rs-danger-bg)',
          border: '1px solid var(--rs-danger)',
          color: 'var(--rs-danger)',
          padding: '12px 16px',
          borderRadius: 'var(--rs-radius)',
          marginBottom: '16px',
          fontSize: '13px'
        }}>
          {error}
        </div>
      )}

      <div style={{ marginBottom: '16px' }}>
        <input
          type="text"
          placeholder="Search by product name or SKU..."
          value={search}
          onChange={(e) => setSearch(e.target.value)}
          style={{
            width: '100%',
            maxWidth: '360px',
            border: '1px solid var(--rs-neutral-300)',
            borderRadius: 'var(--rs-radius)',
            padding: '8px 12px',
            fontSize: '13px',
            color: 'var(--rs-neutral-900)',
            background: 'var(--rs-white)',
            boxSizing: 'border-box',
          }}
        />
      </div>

      {loading ? (
        <div style={{ textAlign: 'center', padding: '64px', color: 'var(--rs-neutral-600)' }}>Loading...</div>
      ) : filtered.length === 0 ? (
        <div style={{ textAlign: 'center', padding: '64px', color: 'var(--rs-neutral-600)' }}>
          <p>{search ? 'No variants match your search.' : 'No stock data found. Add stock to get started.'}</p>
        </div>
      ) : (
        <div style={{
          background: 'var(--rs-white)',
          borderRadius: 'var(--rs-radius)',
          border: '1px solid var(--rs-neutral-300)',
          overflow: 'hidden'
        }}>
          {/* Scrolls horizontally on narrow viewports instead of wrapping headers/cells */}
          <div style={{ overflowX: 'auto' }}>
            <table style={{ width: '100%', minWidth: '720px', borderCollapse: 'collapse', fontSize: '14px' }}>
              <thead>
                <tr style={{ background: 'var(--rs-neutral-100)', borderBottom: '1px solid var(--rs-neutral-300)' }}>
                  <th style={{ ...thStyle, textAlign: 'left' }}>Product</th>
                  <th style={{ ...thStyle, textAlign: 'left' }}>SKU</th>
                  <th style={{ ...thStyle, textAlign: 'left' }}>Variant</th>
                  <th style={{ ...thStyle, textAlign: 'right' }}>On hand</th>
                  <th style={{ ...thStyle, textAlign: 'right' }}>Cost price</th>
                  <th style={{ ...thStyle, textAlign: 'right' }}>Stock value</th>
                  <th style={{ ...thStyle, textAlign: 'left' }}>Last updated</th>
                </tr>
              </thead>
              <tbody>
                {filtered.map((item, index) => (
                  <tr
                    key={item.inventoryStockId}
                    style={{
                      borderBottom: index < filtered.length - 1 ? '1px solid var(--rs-neutral-300)' : 'none',
                      transition: 'background 0.15s'
                    }}
                    onMouseEnter={e => (e.currentTarget.style.background = 'var(--rs-neutral-100)')}
                    onMouseLeave={e => (e.currentTarget.style.background = 'var(--rs-white)')}
                  >
                    <td style={{ ...tdStyle, fontWeight: '500', color: 'var(--rs-neutral-900)' }}>{item.productName}</td>
                    <td style={{ ...tdStyle, color: 'var(--rs-neutral-600)', fontFamily: 'monospace', fontSize: '12px' }}>{item.sku}</td>
                    <td style={{ ...tdStyle, color: 'var(--rs-neutral-600)' }}>
                      {[item.size, item.color].filter(Boolean).join(' / ') || '—'}
                    </td>
                    <td style={{
                      ...tdStyle,
                      textAlign: 'right',
                      fontWeight: '600',
                      color: item.quantityOnHand === 0 ? 'var(--rs-danger)' : 'var(--rs-neutral-900)',
                    }}>
                      {item.quantityOnHand}
                    </td>
                    <td style={{ ...tdStyle, textAlign: 'right', color: 'var(--rs-neutral-600)' }}>
                      {costText(item.costPrice)}
                    </td>
                    <td style={{ ...tdStyle, textAlign: 'right', fontWeight: '500', color: 'var(--rs-neutral-900)' }}>
                      {costText(item.inventoryValue)}
                    </td>
                    <td style={{ ...tdStyle, color: 'var(--rs-neutral-600)', fontSize: '12px' }}>
                      {new Date(item.lastUpdatedAt).toLocaleDateString('en-IN', {
                        day: '2-digit', month: 'short', year: 'numeric',
                      })}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <div style={{
            padding: '12px 16px',
            borderTop: '1px solid var(--rs-neutral-300)',
            display: 'flex',
            justifyContent: 'space-between',
            fontSize: '12px',
            color: 'var(--rs-neutral-600)'
          }}>
            <span>{filtered.length} variants · {totalUnits.toLocaleString()} units</span>
            <span style={{ fontWeight: '500', color: 'var(--rs-neutral-900)' }}>
              Total: {costHidden ? COST_HIDDEN : costText(totalValue)}
            </span>
          </div>
        </div>
      )}
    </div>
  );
}