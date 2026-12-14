import { useEffect, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { productService } from '../../services/catalog/productService';
import { variantService } from '../../services/catalog/variantService';
import { inventoryService } from '../../services/inventory/inventoryService';
import type { AdjustStockRequest, AdjustmentType } from '../../types/inventory';
import type { ProductVariant } from '../../types/catalog';

const TYPES: { value: AdjustmentType; label: string; sign: 'negative' | 'positive' | 'both' }[] = [
  { value: 'Damage', label: 'Damage', sign: 'negative' },
  { value: 'Loss', label: 'Loss', sign: 'negative' },
  { value: 'Theft', label: 'Theft', sign: 'negative' },
  { value: 'Correction', label: 'Correction', sign: 'both' },
  { value: 'FoundStock', label: 'Found stock', sign: 'positive' },
];

interface VariantOption {
  variantId: string;
  label: string;
}

export default function StockAdjustmentPage() {
  const navigate = useNavigate();
  const [variantOptions, setVariantOptions] = useState<VariantOption[]>([]);
  const [form, setForm] = useState<AdjustStockRequest>({
    productVariantId: '',
    adjustmentType: 'Damage',
    quantityChange: -1,
    reason: '',
  });
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [success, setSuccess] = useState<string | null>(null);

  useEffect(() => {
    const loadVariants = async () => {
      try {
        const productsRes = await productService.getAll({ isActive: true });
        const products = productsRes.data;
        const variantPromises = products.map(p =>
          variantService.getAll(p.id, true).then(res =>
            res.data.map((v: ProductVariant) => ({
              variantId: v.id,
              label: `${p.name} — ${v.sku}${v.size ? ` (${v.size}` : ''}${v.color ? `, ${v.color})` : v.size ? ')' : ''}`,
            }))
          ).catch(() => [])
        );
        const results = await Promise.all(variantPromises);
        setVariantOptions(results.flat());
      } catch {
        setError('Failed to load product variants.');
      }
    };
    loadVariants();
  }, []);

  const selectedType = TYPES.find(t => t.value === form.adjustmentType)!;

  const handleTypeChange = (type: AdjustmentType) => {
    const t = TYPES.find(x => x.value === type)!;
    setForm(prev => ({
      ...prev,
      adjustmentType: type,
      quantityChange:
        t.sign === 'negative' ? -Math.abs(prev.quantityChange) :
        t.sign === 'positive' ? Math.abs(prev.quantityChange) :
        prev.quantityChange,
    }));
  };

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError(null);
    setSuccess(null);
    if (!form.productVariantId) { setError('Please select a product variant.'); return; }
    if (form.quantityChange === 0) { setError('Quantity change cannot be zero.'); return; }
    if (!form.reason.trim()) { setError('Reason is required.'); return; }
    setSubmitting(true);
    try {
      const result = await inventoryService.adjustStock(form);
      setSuccess(`Adjustment recorded. Updated on-hand quantity: ${result.updatedQuantityOnHand} units.`);
      setForm(prev => ({ ...prev, productVariantId: '', reason: '', quantityChange: -1 }));
    } catch (err: any) {
      setError(err?.response?.data?.error ?? 'Failed to record adjustment.');
    } finally {
      setSubmitting(false);
    }
  };

  const inputStyle = {
    width: '100%',
    padding: '8px 12px',
    border: '1px solid var(--rs-neutral-300)',
    borderRadius: 'var(--rs-radius)',
    fontSize: '14px',
    outline: 'none',
    boxSizing: 'border-box' as const,
    background: 'var(--rs-white)',
    color: 'var(--rs-neutral-900)',
  };

  const labelStyle = {
    display: 'block',
    fontSize: '13px',
    fontWeight: '500',
    color: 'var(--rs-neutral-900)',
    marginBottom: '6px',
  };

  return (
    <div style={{ padding: '32px', maxWidth: '640px' }}>
      <button
        onClick={() => navigate('/inventory')}
        style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', background: 'none', border: 'none', cursor: 'pointer', padding: 0, marginBottom: '16px' }}
      >
        ← Back to inventory
      </button>
      <h2 style={{ fontSize: '22px', fontWeight: '600', color: 'var(--rs-neutral-900)', margin: '0 0 24px 0' }}>Stock Adjustment</h2>

      {success && (
        <div style={{ background: 'var(--rs-success-bg)', border: '1px solid var(--rs-success)', borderRadius: 'var(--rs-radius)', padding: '12px 16px', color: 'var(--rs-success)', marginBottom: '16px' }}>
          {success}
        </div>
      )}
      {error && (
        <div style={{ background: 'var(--rs-danger-bg)', border: '1px solid var(--rs-danger)', borderRadius: 'var(--rs-radius)', padding: '12px 16px', color: 'var(--rs-danger)', marginBottom: '16px' }}>
          {error}
        </div>
      )}

      <form onSubmit={handleSubmit} style={{ background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: '24px' }}>
        <div style={{ marginBottom: '16px' }}>
          <label style={labelStyle}>Product variant <span style={{ color: 'var(--rs-danger)' }}>*</span></label>
          <select
            value={form.productVariantId}
            onChange={e => setForm(p => ({ ...p, productVariantId: e.target.value }))}
            style={inputStyle}
          >
            <option value="">— Select a variant —</option>
            {variantOptions.map(v => (
              <option key={v.variantId} value={v.variantId}>{v.label}</option>
            ))}
          </select>
        </div>

        <div style={{ marginBottom: '16px' }}>
          <label style={labelStyle}>Adjustment type <span style={{ color: 'var(--rs-danger)' }}>*</span></label>
          <div style={{ display: 'flex', flexWrap: 'wrap', gap: '8px' }}>
            {TYPES.map(t => (
              <button
                key={t.value}
                type="button"
                onClick={() => handleTypeChange(t.value)}
                style={{
                  padding: '6px 14px',
                  borderRadius: '20px',
                  fontSize: '13px',
                  border: `1px solid ${form.adjustmentType === t.value ? 'var(--rs-primary)' : 'var(--rs-neutral-300)'}`,
                  background: form.adjustmentType === t.value ? 'var(--rs-primary)' : 'var(--rs-white)',
                  color: form.adjustmentType === t.value ? 'var(--rs-white)' : 'var(--rs-neutral-900)',
                  cursor: 'pointer',
                }}
              >
                {t.label}
              </button>
            ))}
          </div>
        </div>

        <div style={{ marginBottom: '16px' }}>
          <label style={labelStyle}>Quantity change <span style={{ color: 'var(--rs-danger)' }}>*</span></label>
          <input
            type="number"
            value={form.quantityChange}
            onChange={e => setForm(p => ({ ...p, quantityChange: Number(e.target.value) }))}
            style={inputStyle}
          />
          <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', margin: '4px 0 0 0' }}>
            {selectedType.sign === 'negative' && 'Must be negative (e.g. -5)'}
            {selectedType.sign === 'positive' && 'Must be positive (e.g. 5)'}
            {selectedType.sign === 'both' && 'Negative to reduce, positive to increase'}
          </p>
        </div>

        <div style={{ marginBottom: '24px' }}>
          <label style={labelStyle}>Reason <span style={{ color: 'var(--rs-danger)' }}>*</span></label>
          <textarea
            value={form.reason}
            onChange={e => setForm(p => ({ ...p, reason: e.target.value }))}
            maxLength={500}
            rows={3}
            placeholder="Explain the reason for this adjustment..."
            style={{ ...inputStyle, resize: 'vertical' }}
          />
        </div>

        <div style={{ display: 'flex', justifyContent: 'flex-end', gap: '12px' }}>
          <button
            type="button"
            onClick={() => navigate('/inventory')}
            style={{ padding: '8px 16px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', background: 'var(--rs-white)', color: 'var(--rs-neutral-900)', fontSize: '14px', cursor: 'pointer' }}
          >
            Cancel
          </button>
          <button
            type="submit"
            disabled={submitting}
            style={{ padding: '8px 20px', background: 'var(--rs-primary)', color: 'var(--rs-white)', border: 'none', borderRadius: 'var(--rs-radius)', fontSize: '14px', fontWeight: '500', cursor: submitting ? 'not-allowed' : 'pointer', opacity: submitting ? 0.7 : 1 }}
          >
            {submitting ? 'Saving...' : 'Record adjustment'}
          </button>
        </div>
      </form>
    </div>
  );
}