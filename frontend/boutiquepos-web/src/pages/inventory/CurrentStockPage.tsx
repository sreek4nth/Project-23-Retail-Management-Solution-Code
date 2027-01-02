// src/pages/inventory/CurrentStockPage.tsx
// Phase 10.1 Responsive Review: table wrapped in horizontal-scroll container and
// header/cell text set to nowrap, so narrow (tablet-portrait) viewports scroll
// sideways instead of wrapping column headers onto multiple lines. Logic unchanged.

import { useEffect, useState } from 'react';
import { costText, COST_HIDDEN } from '../../services/catalog/costText';
import { useNavigate } from 'react-router-dom';
import { inventoryService } from '../../services/inventory/inventoryService';
import type { CurrentStockItem } from '../../types/inventory';

const NO_BRAND = '__none__';

// Unique [id, name] pairs, sorted by name (empty ids dropped).
function uniqueOptions(pairs: string[][]): string[][] {
  const seen = new Map<string, string>();
  pairs.forEach(([id, name]) => { if (id && !seen.has(id)) seen.set(id, name || '(no name)'); });
  return [...seen.entries()].sort((a, b) => a[1].localeCompare(b[1]));
}

export default function CurrentStockPage() {
  const navigate = useNavigate();
  const [items, setItems] = useState<CurrentStockItem[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [search, setSearch] = useState('');
  // ENH-31: filter by category and brand; the units and the stock value total follow the filter.
  const [categoryId, setCategoryId] = useState('');
  const [brandId, setBrandId] = useState(''); // '' = all, NO_BRAND = products without a brand

  useEffect(() => {
    inventoryService
      .getCurrentStock()
      .then(setItems)
      .catch(() => setError('Failed to load current stock.'))
      .finally(() => setLoading(false));
  }, []);

  const categories = uniqueOptions(items.map((i) => [i.categoryId ?? '', i.categoryName ?? '']));
  const brands = uniqueOptions(items.filter((i) => i.brandId).map((i) => [i.brandId as string, i.brandName ?? '']));
  const hasNoBrand = items.some((i) => !i.brandId);

  const filtered = items.filter(
    (i) =>
      (i.productName.toLowerCase().includes(search.toLowerCase()) ||
        i.sku.toLowerCase().includes(search.toLowerCase())) &&
      (!categoryId || i.categoryId === categoryId) &&
      (!brandId || (brandId === NO_BRAND ? !i.brandId : i.brandId === brandId)),
  );
  const filterOn = !!(search || categoryId || brandId);

  // W2 slice 3: the server leaves cost out for users who may not see it.
  const costHidden = filtered.some((i) => i.inventoryValue == null);
  const totalValue = filtered.reduce((sum, i) => sum + (i.inventoryValue ?? 0), 0);
  const totalUnits = filtered.reduce((sum, i) => sum + i.quantityOnHand, 0);

  const thStyle: React.CSSProperties = {
    padding: '12px 16px', color: 'var(--rs-neutral-600)', fontWeight: 500, whiteSpace: 'nowrap',
  };
  const tdStyle: React.CSSProperties = { padding: '12px 16px', whiteSpace: 'nowrap' };

  return (
    <div className="ui-page rms-legacy">
      <button
        onClick={() => navigate('/inventory')}
        style={{ background: 'none', border: 'none', color: 'var(--rs-neutral-600)', fontSize: '13px', cursor: 'pointer', marginBottom: '16px', padding: 0 }}
      >
        ← Back to inventory
      </button>

      <div className="ui-head">
        <h1 className="ui-title">Current Stock</h1>
        <button
          onClick={() => navigate('/inventory/stock-entry')}
          className="ui-button is-primary"
        >
          + Add stock
        </button>
      </div>

      {error && (
        <div className="ui-note is-danger">
          {error}
        </div>
      )}

      <div className="rms-stock-filters">
        <input
          type="text"
          className="ui-input"
          aria-label="Search by product name or SKU"
          placeholder="Search by product name or SKU..."
          value={search}
          onChange={(e) => setSearch(e.target.value)}
        />
        <select className="ui-input" aria-label="Category" data-testid="stock-filter-category"
          value={categoryId} onChange={(e) => setCategoryId(e.target.value)}>
          <option value="">All categories</option>
          {categories.map(([id, name]) => <option key={id} value={id}>{name}</option>)}
        </select>
        <select className="ui-input" aria-label="Brand" data-testid="stock-filter-brand"
          value={brandId} onChange={(e) => setBrandId(e.target.value)}>
          <option value="">All brands</option>
          {brands.map(([id, name]) => <option key={id} value={id}>{name}</option>)}
          {hasNoBrand && <option value={NO_BRAND}>No brand</option>}
        </select>
        {filterOn && (
          <button type="button" className="ui-button" onClick={() => { setSearch(''); setCategoryId(''); setBrandId(''); }}>
            Clear filters
          </button>
        )}
      </div>

      {loading ? (
        <div style={{ textAlign: 'center', padding: '64px', color: 'var(--rs-neutral-600)' }}>Loading...</div>
      ) : filtered.length === 0 ? (
        <div style={{ textAlign: 'center', padding: '64px', color: 'var(--rs-neutral-600)' }}>
          <p>{search ? 'No variants match your search.' : 'No stock data found. Add stock to get started.'}</p>
        </div>
      ) : (
        <div className="ui-panel is-flush ui-table-wrap">
          {/* Scrolls horizontally on narrow viewports instead of wrapping headers/cells */}
          <div style={{ overflowX: 'auto' }}>
            <table className="ui-table" style={{ minWidth: '720px' }}>
              <thead>
                <tr>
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
                {filtered.map((item) => (
                  <tr
                    key={item.inventoryStockId}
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
            <span data-testid="stock-filter-count">{filtered.length} variants · {totalUnits.toLocaleString()} units{filterOn ? ' (filtered)' : ''}</span>
            <span data-testid="stock-filter-total" style={{ fontWeight: '500', color: 'var(--rs-neutral-900)' }}>
              {filterOn ? 'Total (filtered)' : 'Total'}: {costHidden ? COST_HIDDEN : costText(totalValue)}
            </span>
          </div>
        </div>
      )}
    </div>
  );
}