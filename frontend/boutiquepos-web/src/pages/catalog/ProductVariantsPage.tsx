import { useState, useEffect, useCallback } from 'react';
import { COST_HIDDEN } from '../../services/catalog/costText';
import { useParams, useNavigate } from 'react-router-dom';
import { VariantForm } from '../../components/catalog/VariantForm';
import VariantUnitsPanel from '../../components/catalog/VariantUnitsPanel';
import VariantBarcodesPanel from '../../components/catalog/VariantBarcodesPanel';
import VariantRatesPanel from '../../components/catalog/VariantRatesPanel';
import PriceHistoryPanel from '../../components/catalog/PriceHistoryPanel';
import { useAuth } from '../../auth/useAuth';
import { variantService } from '../../services/catalog/variantService';
import { productService } from '../../services/catalog/productService';
import type { ProductVariant, VariantFormData, Product } from '../../types/catalog';

type Modal = { mode: 'create' } | { mode: 'edit'; variant: ProductVariant } | null;

export default function ProductVariantsPage() {
  const { productId } = useParams<{ productId: string }>();
  const navigate = useNavigate();
  const [product, setProduct] = useState<Product | null>(null);
  const [variants, setVariants] = useState<ProductVariant[]>([]);
  const [loading, setLoading] = useState(true);
  const [modal, setModal] = useState<Modal>(null);
  const [submitting, setSubmitting] = useState(false);
  const [formError, setFormError] = useState('');
  const [pageError, setPageError] = useState('');
  // W1 slice 6b: the item whose units are shown under the table.
  const [unitsFor, setUnitsFor] = useState<ProductVariant | null>(null);
  const [barcodesFor, setBarcodesFor] = useState<ProductVariant | null>(null); // W7-4 (GAP-W7-003)
  // W1 slice 7a: the item whose rates are shown under the table.
  const [ratesFor, setRatesFor] = useState<ProductVariant | null>(null);
  // W1 slice 7b: the item whose price history is shown (Owner/Manager only, it shows cost).
  const [historyFor, setHistoryFor] = useState<ProductVariant | null>(null);
  const { user } = useAuth();
  const canChangeUnits = user?.role === 'BoutiqueOwner' || user?.role === 'SuperAdmin' || user?.role === 'StoreManager';

  const load = useCallback(async () => {
    if (!productId) return;
    setLoading(true);
    setPageError('');
    try {
      const [prodRes, varRes] = await Promise.all([
        productService.getById(productId),
        variantService.getAll(productId, true),
      ]);
      setProduct(prodRes.data);
      setVariants(varRes.data);
    } catch {
      setPageError('Failed to load variants. Please try again.');
    } finally {
      setLoading(false);
    }
  }, [productId]);

  useEffect(() => { load(); }, [load]);

  const handleSubmit = async (data: VariantFormData) => {
    if (!productId) return;
    setSubmitting(true);
    setFormError('');
    try {
      if (modal?.mode === 'edit') {
        await variantService.update(productId, modal.variant.id, data);
      } else {
        await variantService.create(productId, data);
      }
      setModal(null);
      await load();
    } catch (err: any) {
      setFormError(err?.response?.data?.error ?? 'An error occurred. Please try again.');
    } finally {
      setSubmitting(false);
    }
  };

  const handleDeactivate = async (variantId: string, sku: string) => {
    if (!productId) return;
    if (!confirm(`Deactivate variant "${sku}"?`)) return;
    try {
      await variantService.deactivate(productId, variantId);
      await load();
    } catch (err: any) {
      alert(err?.response?.data?.error ?? 'Failed to deactivate variant.');
    }
  };

  return (
    <div style={{ padding: '24px', maxWidth: '1000px', margin: '0 auto' }}>
      {/* Breadcrumb */}
      <div style={{ display: 'flex', alignItems: 'center', gap: '8px', fontSize: '13px', color: 'var(--rs-neutral-600)', marginBottom: '16px' }}>
        <button
          onClick={() => navigate('/catalog/products')}
          style={{ background: 'none', border: 'none', color: 'var(--rs-primary)', cursor: 'pointer', padding: 0, fontSize: '13px' }}
        >
          Products
        </button>
        <span>/</span>
        <span style={{ color: 'var(--rs-neutral-900)', fontWeight: 500 }}>{product?.name ?? 'Variants'}</span>
      </div>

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
        <div>
          <h1 style={{ fontSize: '20px', fontWeight: '600', color: 'var(--rs-neutral-900)', margin: 0 }}>
            {product ? `${product.name} — Variants` : 'Product Variants'}
          </h1>
          {product && (
            <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: '4px 0 0 0' }}>
              Code: <span style={{ fontFamily: 'monospace' }}>{product.productCode}</span>
              {' · '}Category: {product.categoryName}
              {product.brandName ? ` · Brand: ${product.brandName}` : ''}
            </p>
          )}
        </div>
        <button
          onClick={() => { setFormError(''); setModal({ mode: 'create' }); }}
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
          + Add Variant
        </button>
      </div>

      {pageError && (
        <div style={{
          background: 'var(--rs-danger-bg)',
          border: '1px solid var(--rs-danger)',
          color: 'var(--rs-danger)',
          padding: '12px 16px',
          borderRadius: 'var(--rs-radius)',
          marginBottom: '16px',
          fontSize: '13px'
        }}>
          {pageError}
        </div>
      )}

      {loading ? (
        <div style={{ textAlign: 'center', padding: '64px', color: 'var(--rs-neutral-600)' }}>
          Loading variants...
        </div>
      ) : variants.length === 0 ? (
        <div style={{ textAlign: 'center', padding: '64px', color: 'var(--rs-neutral-600)' }}>
          <p style={{ fontSize: '16px', margin: 0 }}>No variants yet</p>
          <p style={{ fontSize: '13px', marginTop: '4px' }}>Add your first variant with SKU, size, color, and pricing</p>
        </div>
      ) : (
        <div style={{
          background: 'var(--rs-white)',
          borderRadius: 'var(--rs-radius)',
          border: '1px solid var(--rs-neutral-300)',
          overflowX: 'auto'
        }}>
          <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '14px' }}>
            <thead>
              <tr style={{ background: 'var(--rs-neutral-100)', borderBottom: '1px solid var(--rs-neutral-300)' }}>
                <th style={{ textAlign: 'left', padding: '12px 16px', color: 'var(--rs-neutral-600)', fontWeight: '500' }}>SKU</th>
                <th style={{ textAlign: 'left', padding: '12px 16px', color: 'var(--rs-neutral-600)', fontWeight: '500' }}>Size</th>
                <th style={{ textAlign: 'left', padding: '12px 16px', color: 'var(--rs-neutral-600)', fontWeight: '500' }}>Color</th>
                <th style={{ textAlign: 'right', padding: '12px 16px', color: 'var(--rs-neutral-600)', fontWeight: '500' }}>Cost (₹)</th>
                <th style={{ textAlign: 'right', padding: '12px 16px', color: 'var(--rs-neutral-600)', fontWeight: '500' }}>Selling (₹)</th>
                <th style={{ textAlign: 'right', padding: '12px 16px', color: 'var(--rs-neutral-600)', fontWeight: '500' }}>MRP (Rs.)</th>
                <th style={{ textAlign: 'right', padding: '12px 16px', color: 'var(--rs-neutral-600)', fontWeight: '500' }}>Actions</th>
              </tr>
            </thead>
            <tbody>
              {variants.map((v, index) => (
                <tr
                  key={v.id}
                  style={{
                    borderBottom: index < variants.length - 1 ? '1px solid var(--rs-neutral-300)' : 'none',
                    transition: 'background 0.15s'
                  }}
                  onMouseEnter={e => (e.currentTarget.style.background = 'var(--rs-neutral-100)')}
                  onMouseLeave={e => (e.currentTarget.style.background = 'var(--rs-white)')}
                >
                  <td style={{ padding: '12px 16px', fontFamily: 'monospace', fontSize: '12px', fontWeight: '500', color: 'var(--rs-neutral-900)' }}>{v.sku}</td>
                  <td style={{ padding: '12px 16px', color: 'var(--rs-neutral-600)' }}>{v.size || '—'}</td>
                  <td style={{ padding: '12px 16px', color: 'var(--rs-neutral-600)' }}>{v.color || '—'}</td>
                  <td style={{ padding: '12px 16px', textAlign: 'right', color: 'var(--rs-neutral-900)' }}>{v.costPrice == null ? COST_HIDDEN : v.costPrice.toFixed(2)}</td>
                  <td style={{ padding: '12px 16px', textAlign: 'right', fontWeight: '500', color: 'var(--rs-neutral-900)' }}>{v.sellingPrice.toFixed(2)}</td>
                  <td style={{ padding: '12px 16px', textAlign: 'right', color: 'var(--rs-neutral-600)' }}>{v.mrp != null ? v.mrp.toFixed(2) : '-'}</td>
                  <td style={{ padding: '12px 16px', textAlign: 'right' }}>
                    {canChangeUnits && (
                      <button
                        onClick={() => setHistoryFor(v)}
                        style={{ color: 'var(--rs-primary)', background: 'none', border: 'none', fontSize: '13px', fontWeight: '500', cursor: 'pointer', marginRight: '12px' }}
                      >
                        History
                      </button>
                    )}
                    <button
                      onClick={() => setRatesFor(v)}
                      style={{ color: 'var(--rs-primary)', background: 'none', border: 'none', fontSize: '13px', fontWeight: '500', cursor: 'pointer', marginRight: '12px' }}
                    >
                      Rates
                    </button>
                    <button
                      onClick={() => setBarcodesFor(v)}
                      style={{ color: 'var(--rs-primary)', background: 'none', border: 'none', fontSize: '13px', fontWeight: '500', cursor: 'pointer', marginRight: '12px' }}
                    >
                      Barcodes
                    </button>
                    <button
                      onClick={() => setUnitsFor(v)}
                      style={{ color: 'var(--rs-primary)', background: 'none', border: 'none', fontSize: '13px', fontWeight: '500', cursor: 'pointer', marginRight: '12px' }}
                    >
                      Units
                    </button>
                    <button
                      onClick={() => { setFormError(''); setModal({ mode: 'edit', variant: v }); }}
                      style={{ color: 'var(--rs-primary)', background: 'none', border: 'none', fontSize: '13px', fontWeight: '500', cursor: 'pointer', marginRight: '12px' }}
                    >
                      Edit
                    </button>
                    <button
                      onClick={() => handleDeactivate(v.id, v.sku)}
                      style={{ color: 'var(--rs-danger)', background: 'none', border: 'none', fontSize: '13px', fontWeight: '500', cursor: 'pointer' }}
                    >
                      Deactivate
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {historyFor && productId && canChangeUnits && (
        <PriceHistoryPanel
          key={historyFor.id}
          productId={productId}
          variantId={historyFor.id}
          sku={historyFor.sku}
          onClose={() => setHistoryFor(null)}
        />
      )}

      {ratesFor && productId && (
        <VariantRatesPanel
          key={ratesFor.id}
          productId={productId}
          variantId={ratesFor.id}
          sku={ratesFor.sku}
          canChange={canChangeUnits}
          onClose={() => setRatesFor(null)}
        />
      )}

      {barcodesFor && productId && (
        <VariantBarcodesPanel
          key={barcodesFor.id}
          productId={productId}
          variantId={barcodesFor.id}
          sku={barcodesFor.sku}
          canChange={canChangeUnits}
          onClose={() => setBarcodesFor(null)}
        />
      )}

      {unitsFor && productId && (
        <VariantUnitsPanel
          key={unitsFor.id}
          productId={productId}
          variantId={unitsFor.id}
          sku={unitsFor.sku}
          canChange={canChangeUnits}
          onClose={() => setUnitsFor(null)}
        />
      )}

      {modal && (
        <div style={{
          position: 'fixed',
          inset: 0,
          background: 'rgba(0,0,0,0.4)',
          display: 'flex',
          alignItems: 'center',
          justifyContent: 'center',
          zIndex: 50,
          padding: '16px'
        }}>
          <div style={{
            background: 'var(--rs-white)',
            borderRadius: 'var(--rs-radius)',
            boxShadow: '0 20px 60px rgba(0,0,0,0.2)',
            width: '100%',
            maxWidth: '440px',
            padding: '24px'
          }}>
            <h2 style={{ fontSize: '16px', fontWeight: '600', color: 'var(--rs-neutral-900)', margin: '0 0 16px 0' }}>
              {modal.mode === 'edit' ? 'Edit Variant' : 'New Variant'}
            </h2>
            <VariantForm
              initial={modal.mode === 'edit' ? modal.variant : undefined}
              onSubmit={handleSubmit}
              onCancel={() => setModal(null)}
              loading={submitting}
              error={formError}
            />
          </div>
        </div>
      )}
    </div>
  );
}
