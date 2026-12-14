import { useEffect, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { inventoryService } from '../../services/inventory/inventoryService';
import { productSearchService } from '../../services/billing/productSearchService';
import type { LowStockItem } from '../../types/inventory';
import type { SellableProductSearchResult } from '../../types/billing';

export default function LowStockPage() {
  const navigate = useNavigate();
  const [items, setItems] = useState<LowStockItem[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  // "Set Threshold" form state — lets an owner configure a threshold for any
  // variant, including ones that don't appear in the list below yet (e.g. Cotton
  // Kurti at 0 stock never shows up here until a threshold is actually set).
  const [showForm, setShowForm] = useState(false);
  const [searchTerm, setSearchTerm] = useState('');
  const [searchResults, setSearchResults] = useState<SellableProductSearchResult[]>([]);
  const [searching, setSearching] = useState(false);
  const [selectedVariant, setSelectedVariant] = useState<SellableProductSearchResult | null>(null);
  const [threshold, setThreshold] = useState('5');
  const [formError, setFormError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);

  useEffect(() => {
    load();
  }, []);

  useEffect(() => {
    const timer = setTimeout(() => {
      if (searchTerm.trim().length >= 2) runSearch(searchTerm.trim());
      else setSearchResults([]);
    }, 300);
    return () => clearTimeout(timer);
  }, [searchTerm]);

  const load = () => {
    setLoading(true);
    inventoryService.getLowStock()
      .then(setItems)
      .catch(() => setError('Failed to load low stock data.'))
      .finally(() => setLoading(false));
  };

  const runSearch = async (term: string) => {
    try {
      setSearching(true);
      const response = await productSearchService.search(term);
      setSearchResults(response.data);
    } finally {
      setSearching(false);
    }
  };

  const resetForm = () => {
    setSearchTerm('');
    setSearchResults([]);
    setSelectedVariant(null);
    setThreshold('5');
    setFormError(null);
  };

  const handleSetThreshold = async () => {
    if (!selectedVariant) {
      setFormError('Search for and select a product variant first.');
      return;
    }
    const thresholdNum = parseInt(threshold, 10);
    if (isNaN(thresholdNum) || thresholdNum < 0) {
      setFormError('Enter a valid threshold quantity (0 or more).');
      return;
    }

    try {
      setSaving(true);
      setFormError(null);
      await inventoryService.setLowStockConfig(selectedVariant.productVariantId, thresholdNum);
      resetForm();
      setShowForm(false);
      load();
    } catch (err: any) {
      setFormError(err?.response?.data?.error || err?.response?.data?.message || 'Failed to set threshold.');
    } finally {
      setSaving(false);
    }
  };

  const variantLabel = (v: SellableProductSearchResult) =>
    `${v.productName}${v.size ? ` · ${v.size}` : ''}${v.color ? ` · ${v.color}` : ''} (${v.sku})`;

  const getBadge = (item: LowStockItem) => {
    if (item.quantityOnHand === 0) return { label: 'Out of stock', bg: 'var(--rs-danger-bg)', color: 'var(--rs-danger)' };
    if (item.shortfall >= item.thresholdQuantity * 0.75) return { label: 'Critical', bg: 'var(--rs-warning-bg)', color: 'var(--rs-warning)' };
    return { label: 'Low stock', bg: 'var(--rs-warning-bg)', color: 'var(--rs-warning)' };
  };

  return (
    <div style={{ padding: '32px', maxWidth: '1000px' }}>
      <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', marginBottom: '24px' }}>
        <h2 style={{ fontSize: '22px', fontWeight: '600', color: 'var(--rs-neutral-900)', margin: 0 }}>Low Stock</h2>
        <div style={{ display: 'flex', gap: '12px' }}>
          <button
            onClick={() => { setShowForm((prev) => !prev); if (showForm) resetForm(); }}
            style={{ padding: '8px 16px', background: 'var(--rs-white)', color: 'var(--rs-primary)', border: '1px solid var(--rs-primary)', borderRadius: 'var(--rs-radius)', fontSize: '14px', cursor: 'pointer', fontWeight: '500' }}
          >
            {showForm ? 'Cancel' : '+ Set Threshold'}
          </button>
          <button
            onClick={() => navigate('/inventory/stock-entry')}
            style={{ padding: '8px 16px', background: 'var(--rs-primary)', color: 'var(--rs-white)', border: 'none', borderRadius: 'var(--rs-radius)', fontSize: '14px', cursor: 'pointer', fontWeight: '500' }}
          >
            + Add stock
          </button>
        </div>
      </div>

      {showForm && (
        <div style={{ background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: '20px', marginBottom: '20px', maxWidth: '480px' }}>
          <h3 style={{ fontSize: '15px', fontWeight: 600, marginBottom: '12px' }}>Set Low Stock Threshold</h3>

          {formError && <p style={{ color: 'var(--rs-danger)', marginBottom: '10px', fontSize: '13px' }}>{formError}</p>}

          <label style={{ display: 'block', marginBottom: '4px', fontSize: '13px', fontWeight: 500 }}>Product / Variant</label>

          {selectedVariant ? (
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', padding: '8px', border: '1px solid var(--rs-primary)', borderRadius: 'var(--rs-radius)', background: 'var(--rs-primary-bg, #eff6ff)', marginBottom: '12px' }}>
              <span style={{ fontSize: '13px' }}>{variantLabel(selectedVariant)}</span>
              <button onClick={() => setSelectedVariant(null)} style={{ fontSize: '12px', color: 'var(--rs-primary)', background: 'none', border: 'none', cursor: 'pointer' }}>
                Change
              </button>
            </div>
          ) : (
            <div style={{ position: 'relative', marginBottom: '12px' }}>
              <input
                value={searchTerm}
                onChange={(e) => setSearchTerm(e.target.value)}
                placeholder="Search by product name or SKU..."
                style={{ display: 'block', width: '100%', padding: '8px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)' }}
              />
              {searching && <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', marginTop: '4px' }}>Searching...</p>}
              {searchResults.length > 0 && (
                <div style={{ position: 'absolute', zIndex: 10, top: '100%', left: 0, right: 0, background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', marginTop: '4px', maxHeight: '220px', overflowY: 'auto', boxShadow: '0 4px 10px rgba(0,0,0,0.08)' }}>
                  {searchResults.map((v) => (
                    <div
                      key={v.productVariantId}
                      onClick={() => { setSelectedVariant(v); setSearchTerm(''); setSearchResults([]); }}
                      style={{ padding: '8px', fontSize: '13px', cursor: 'pointer', borderBottom: '1px solid var(--rs-neutral-100)' }}
                    >
                      {variantLabel(v)}
                    </div>
                  ))}
                </div>
              )}
            </div>
          )}

          <label style={{ display: 'block', marginBottom: '16px' }}>
            <span style={{ fontSize: '13px', fontWeight: 500 }}>Alert when stock falls to or below</span>
            <input
              type="number"
              min="0"
              value={threshold}
              onChange={(e) => setThreshold(e.target.value)}
              style={{ display: 'block', width: '100%', padding: '8px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', marginTop: '4px' }}
            />
          </label>

          <button
            onClick={handleSetThreshold}
            disabled={saving}
            style={{ padding: '8px 16px', background: 'var(--rs-primary)', color: 'var(--rs-white)', border: 'none', borderRadius: 'var(--rs-radius)', fontSize: '14px', cursor: 'pointer', fontWeight: '500' }}
          >
            {saving ? 'Saving...' : 'Save Threshold'}
          </button>
        </div>
      )}

      {error && <div style={{ background: 'var(--rs-danger-bg)', border: '1px solid var(--rs-danger)', borderRadius: 'var(--rs-radius)', padding: '12px 16px', color: 'var(--rs-danger)', marginBottom: '16px' }}>{error}</div>}

      {loading ? (
        <p style={{ color: 'var(--rs-neutral-600)' }}>Loading...</p>
      ) : items.length === 0 ? (
        <div style={{ textAlign: 'center', padding: '64px 0' }}>
          <p style={{ fontSize: '40px', margin: '0 0 12px 0' }}>✅</p>
          <p style={{ fontSize: '18px', fontWeight: '500', color: 'var(--rs-neutral-900)', margin: '0 0 8px 0' }}>All stock levels are healthy</p>
          <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: 0 }}>
            No variants are below their configured thresholds. Use "+ Set Threshold" above to start monitoring a product.
          </p>
        </div>
      ) : (
        <div style={{ background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', overflow: 'hidden' }}>
          <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '14px' }}>
            <thead>
              <tr style={{ background: 'var(--rs-neutral-100)', borderBottom: '1px solid var(--rs-neutral-300)' }}>
                {['Product / SKU', 'Variant', 'On hand', 'Threshold', 'Shortfall', 'Status', ''].map((h, i) => (
                  <th key={i} style={{ textAlign: i >= 2 && i <= 4 ? 'right' : 'left', padding: '12px 16px', fontWeight: '600', color: 'var(--rs-neutral-600)', fontSize: '12px' }}>{h}</th>
                ))}
              </tr>
            </thead>
            <tbody>
              {items.map((item, index) => {
                const badge = getBadge(item);
                return (
                  <tr key={item.productVariantId} style={{ borderBottom: index < items.length - 1 ? '1px solid var(--rs-neutral-300)' : 'none' }}>
                    <td style={{ padding: '12px 16px' }}>
                      <p style={{ fontWeight: '500', color: 'var(--rs-neutral-900)', margin: 0 }}>{item.productName}</p>
                      <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', margin: 0 }}>{item.sku}</p>
                    </td>
                    <td style={{ padding: '12px 16px', color: 'var(--rs-neutral-600)' }}>{[item.size, item.color].filter(Boolean).join(' / ') || '—'}</td>
                    <td style={{ padding: '12px 16px', textAlign: 'right', fontWeight: '600', color: item.quantityOnHand === 0 ? 'var(--rs-danger)' : 'var(--rs-neutral-900)' }}>{item.quantityOnHand}</td>
                    <td style={{ padding: '12px 16px', textAlign: 'right', color: 'var(--rs-neutral-600)' }}>{item.thresholdQuantity}</td>
                    <td style={{ padding: '12px 16px', textAlign: 'right', fontWeight: '600', color: 'var(--rs-danger)' }}>-{item.shortfall}</td>
                    <td style={{ padding: '12px 16px' }}>
                      <span style={{ display: 'inline-block', padding: '2px 10px', borderRadius: '12px', fontSize: '12px', fontWeight: '500', background: badge.bg, color: badge.color }}>
                        {badge.label}
                      </span>
                    </td>
                    <td style={{ padding: '12px 16px', textAlign: 'right' }}>
                      <button
                        onClick={() => navigate(`/inventory/stock-entry`)}
                        style={{ fontSize: '13px', color: 'var(--rs-primary)', background: 'none', border: 'none', cursor: 'pointer', fontWeight: '500' }}
                      >
                        Add stock
                      </button>
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
          <div style={{ padding: '12px 16px', borderTop: '1px solid var(--rs-neutral-300)', fontSize: '12px', color: 'var(--rs-neutral-600)' }}>
            {items.length} variant{items.length !== 1 ? 's' : ''} below threshold
          </div>
        </div>
      )}
    </div>
  );
}