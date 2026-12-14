// src/pages/integrations/ProductMappingPage.tsx
// Phase 10 — Map local product variants to external Shopify/WooCommerce SKUs.
// Phase 10 UI/UX: colors switched to design tokens. Logic unchanged.

import { useEffect, useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { productMappingService } from '../../services/integrations/productMappingService';
import { integrationSyncService } from '../../services/integrations/integrationSyncService';
import { productSearchService } from '../../services/billing/productSearchService';
import type { ProductMapping } from '../../types/integrations';
import type { SellableProductSearchResult } from '../../types/billing';

export default function ProductMappingPage() {
  const { providerId } = useParams();
  const [mappings, setMappings] = useState<ProductMapping[]>([]);
  const [loading, setLoading] = useState(true);
  const [syncing, setSyncing] = useState(false);
  const [message, setMessage] = useState<string | null>(null);

  const [showForm, setShowForm] = useState(false);
  const [formError, setFormError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);

  const [searchTerm, setSearchTerm] = useState('');
  const [searchResults, setSearchResults] = useState<SellableProductSearchResult[]>([]);
  const [searching, setSearching] = useState(false);
  const [selectedVariant, setSelectedVariant] = useState<SellableProductSearchResult | null>(null);

  const [externalProductId, setExternalProductId] = useState('');
  const [externalVariantId, setExternalVariantId] = useState('');
  const [externalSku, setExternalSku] = useState('');

  useEffect(() => {
    if (providerId) load(providerId);
  }, [providerId]);

  useEffect(() => {
    const timer = setTimeout(() => {
      if (searchTerm.trim().length >= 2) runSearch(searchTerm.trim());
      else setSearchResults([]);
    }, 300);
    return () => clearTimeout(timer);
  }, [searchTerm]);

  const load = async (id: string) => {
    setLoading(true);
    const data = await productMappingService.getAll(id);
    setMappings(data);
    setLoading(false);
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
    setExternalProductId('');
    setExternalVariantId('');
    setExternalSku('');
    setFormError(null);
  };

  const handleAddMapping = async () => {
    if (!providerId) return;

    if (!selectedVariant) {
      setFormError('Search for and select a product variant first.');
      return;
    }
    if (!externalProductId.trim() || !externalVariantId.trim() || !externalSku.trim()) {
      setFormError('External Product ID, Variant ID, and SKU are all required.');
      return;
    }

    try {
      setSaving(true);
      setFormError(null);
      await productMappingService.create(providerId, {
        productVariantId: selectedVariant.productVariantId,
        externalProductId: externalProductId.trim(),
        externalVariantId: externalVariantId.trim(),
        externalSku: externalSku.trim(),
      });
      resetForm();
      setShowForm(false);
      await load(providerId);
    } catch (err: any) {
      setFormError(err?.response?.data?.message || err?.response?.data?.error || 'Failed to add mapping.');
    } finally {
      setSaving(false);
    }
  };

  const runProductSync = async () => {
    if (!providerId) return;
    setSyncing(true);
    setMessage(null);
    try {
      const result = await integrationSyncService.syncProducts(providerId);
      setMessage(result.summary);
      await load(providerId);
    } catch (err: any) {
      setMessage(err?.response?.data?.message || 'Sync failed.');
    } finally {
      setSyncing(false);
    }
  };

  const statusBadge = (status: ProductMapping['syncStatus']) => {
    const styles: Record<string, { bg: string; color: string }> = {
      Synced: { bg: 'var(--rs-success-bg)', color: 'var(--rs-success)' },
      Failed: { bg: 'var(--rs-danger-bg)', color: 'var(--rs-danger)' },
      NotSynced: { bg: 'var(--rs-neutral-100)', color: 'var(--rs-neutral-600)' },
    };
    const s = styles[status] || styles.NotSynced;
    return (
      <span style={{ fontSize: '12px', padding: '2px 8px', borderRadius: '999px', background: s.bg, color: s.color }}>
        {status}
      </span>
    );
  };

  const variantLabel = (v: SellableProductSearchResult) =>
    `${v.productName}${v.size ? ` · ${v.size}` : ''}${v.color ? ` · ${v.color}` : ''} (${v.sku})`;

  const inputStyle: React.CSSProperties = {
    display: 'block', width: '100%', padding: '8px 12px',
    border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)',
    boxSizing: 'border-box', fontSize: '14px', background: 'var(--rs-white)', color: 'var(--rs-neutral-900)',
  };

  return (
    <div style={{ padding: '24px' }}>
      <Link to="/integrations" style={{ fontSize: '13px', color: 'var(--rs-primary)', display: 'inline-block', marginBottom: '12px' }}>
        ← Back to Providers
      </Link>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '16px' }}>
        <h1 style={{ fontSize: '22px', fontWeight: 600, color: 'var(--rs-neutral-900)' }}>Product Mapping</h1>
        <div style={{ display: 'flex', gap: '12px' }}>
          <button
            onClick={() => { setShowForm((prev) => !prev); if (showForm) resetForm(); }}
            style={{ background: 'var(--rs-white)', color: 'var(--rs-primary)', padding: '8px 16px', borderRadius: 'var(--rs-radius)', border: '1px solid var(--rs-primary)', fontSize: '14px', cursor: 'pointer' }}
          >
            {showForm ? 'Cancel' : '+ Add Mapping'}
          </button>
          <button
            onClick={runProductSync}
            disabled={syncing}
            style={{ background: 'var(--rs-primary)', color: 'var(--rs-white)', padding: '8px 16px', borderRadius: 'var(--rs-radius)', border: 'none', fontSize: '14px', cursor: syncing ? 'not-allowed' : 'pointer', opacity: syncing ? 0.6 : 1 }}
          >
            {syncing ? 'Syncing...' : 'Sync Now'}
          </button>
        </div>
      </div>

      {showForm && (
        <div style={{ border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: '16px', marginBottom: '20px', maxWidth: '560px', background: 'var(--rs-white)' }}>
          <h3 style={{ fontSize: '15px', fontWeight: 600, marginBottom: '12px', color: 'var(--rs-neutral-900)' }}>New Product Mapping</h3>

          {formError && <p style={{ color: 'var(--rs-danger)', marginBottom: '8px', fontSize: '13px' }}>{formError}</p>}

          <label style={{ display: 'block', marginBottom: '4px' }}>
            <span style={{ fontSize: '13px', fontWeight: 500, color: 'var(--rs-neutral-900)' }}>Product / Variant</span>
          </label>

          {selectedVariant ? (
            <div
              style={{
                display: 'flex', justifyContent: 'space-between', alignItems: 'center',
                padding: '8px 12px', border: '1px solid var(--rs-primary)', borderRadius: 'var(--rs-radius)',
                background: 'var(--rs-primary-tint)', marginBottom: '12px',
              }}
            >
              <span style={{ fontSize: '13px', color: 'var(--rs-neutral-900)' }}>{variantLabel(selectedVariant)}</span>
              <button
                onClick={() => setSelectedVariant(null)}
                style={{ fontSize: '12px', color: 'var(--rs-primary)', background: 'none', border: 'none', cursor: 'pointer' }}
              >
                Change
              </button>
            </div>
          ) : (
            <div style={{ position: 'relative', marginBottom: '12px' }}>
              <input
                value={searchTerm}
                onChange={(e) => setSearchTerm(e.target.value)}
                placeholder="Search by product name or SKU..."
                style={inputStyle}
              />
              {searching && <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', marginTop: '4px' }}>Searching...</p>}

              {searchResults.length > 0 && (
                <div
                  style={{
                    position: 'absolute', zIndex: 10, top: '100%', left: 0, right: 0,
                    background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)',
                    marginTop: '4px', maxHeight: '220px', overflowY: 'auto',
                    boxShadow: '0 4px 10px rgba(0,0,0,0.08)',
                  }}
                >
                  {searchResults.map((v) => (
                    <div
                      key={v.productVariantId}
                      onClick={() => { setSelectedVariant(v); setSearchTerm(''); setSearchResults([]); }}
                      style={{ padding: '8px 12px', fontSize: '13px', cursor: 'pointer', borderBottom: '1px solid var(--rs-neutral-300)', color: 'var(--rs-neutral-900)' }}
                      onMouseEnter={(e) => (e.currentTarget.style.background = 'var(--rs-neutral-100)')}
                      onMouseLeave={(e) => (e.currentTarget.style.background = 'var(--rs-white)')}
                    >
                      {variantLabel(v)}
                    </div>
                  ))}
                </div>
              )}
            </div>
          )}

          <label style={{ display: 'block', marginBottom: '10px' }}>
            <span style={{ fontSize: '13px', fontWeight: 500, color: 'var(--rs-neutral-900)' }}>External Product ID (from Shopify/WooCommerce)</span>
            <input
              value={externalProductId}
              onChange={(e) => setExternalProductId(e.target.value)}
              style={{ ...inputStyle, marginTop: '4px' }}
            />
          </label>

          <label style={{ display: 'block', marginBottom: '10px' }}>
            <span style={{ fontSize: '13px', fontWeight: 500, color: 'var(--rs-neutral-900)' }}>External Variant ID</span>
            <input
              value={externalVariantId}
              onChange={(e) => setExternalVariantId(e.target.value)}
              style={{ ...inputStyle, marginTop: '4px' }}
            />
          </label>

          <label style={{ display: 'block', marginBottom: '16px' }}>
            <span style={{ fontSize: '13px', fontWeight: 500, color: 'var(--rs-neutral-900)' }}>External SKU</span>
            <input
              value={externalSku}
              onChange={(e) => setExternalSku(e.target.value)}
              style={{ ...inputStyle, marginTop: '4px' }}
            />
          </label>

          <button
            onClick={handleAddMapping}
            disabled={saving}
            style={{ background: 'var(--rs-primary)', color: 'var(--rs-white)', padding: '8px 16px', borderRadius: 'var(--rs-radius)', border: 'none', fontSize: '14px', cursor: saving ? 'not-allowed' : 'pointer', opacity: saving ? 0.6 : 1 }}
          >
            {saving ? 'Saving...' : 'Save Mapping'}
          </button>
        </div>
      )}

      {message && <p style={{ color: 'var(--rs-neutral-900)', marginBottom: '12px' }}>{message}</p>}
      {loading && <p style={{ color: 'var(--rs-neutral-600)' }}>Loading...</p>}

      {!loading && mappings.length === 0 && !showForm && (
        <p style={{ color: 'var(--rs-neutral-600)' }}>
          No products mapped yet. Click "+ Add Mapping" to map a product variant to its external SKU.
        </p>
      )}

      {mappings.length > 0 && (
        <table style={{ width: '100%', borderCollapse: 'collapse' }}>
          <thead>
            <tr style={{ textAlign: 'left', borderBottom: '1px solid var(--rs-neutral-300)', background: 'var(--rs-neutral-100)' }}>
              <th style={{ padding: '10px 12px', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-600)' }}>Product</th>
              <th style={{ padding: '10px 12px', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-600)' }}>Local SKU</th>
              <th style={{ padding: '10px 12px', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-600)' }}>External SKU</th>
              <th style={{ padding: '10px 12px', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-600)' }}>Status</th>
              <th style={{ padding: '10px 12px', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-600)' }}>Last Synced</th>
            </tr>
          </thead>
          <tbody>
            {mappings.map((m) => (
              <tr key={m.externalProductMappingId} style={{ borderBottom: '1px solid var(--rs-neutral-300)' }}>
                <td style={{ padding: '10px 12px', fontSize: '13px', color: 'var(--rs-neutral-900)' }}>{m.productName}</td>
                <td style={{ padding: '10px 12px', fontSize: '13px', color: 'var(--rs-neutral-900)', fontFamily: 'monospace' }}>{m.sku}</td>
                <td style={{ padding: '10px 12px', fontSize: '13px', color: 'var(--rs-neutral-900)', fontFamily: 'monospace' }}>{m.externalSku}</td>
                <td style={{ padding: '10px 12px' }}>{statusBadge(m.syncStatus)}</td>
                <td style={{ padding: '10px 12px', fontSize: '13px', color: 'var(--rs-neutral-600)' }}>{m.lastSyncedAt ? new Date(m.lastSyncedAt).toLocaleString() : '—'}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </div>
  );
}