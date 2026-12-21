import { useState, useEffect } from 'react';
import type { ProductVariant, VariantFormData } from '../../types/catalog';

interface Props {
  initial?: ProductVariant;
  onSubmit: (data: VariantFormData) => Promise<void>;
  onCancel: () => void;
  loading?: boolean;
  error?: string;
}

const inputStyle: React.CSSProperties = {
  width: '100%',
  border: '1px solid var(--rs-neutral-300)',
  borderRadius: 'var(--rs-radius)',
  padding: '8px 12px',
  fontSize: '13px',
  color: 'var(--rs-neutral-900)',
  background: 'var(--rs-white)',
  boxSizing: 'border-box',
};

const labelStyle: React.CSSProperties = {
  display: 'block',
  fontSize: '13px',
  fontWeight: 500,
  color: 'var(--rs-neutral-900)',
  marginBottom: '4px',
};

export function VariantForm({ initial, onSubmit, onCancel, loading, error }: Props) {
  // W2 slice 3 (GAP-W1-024): when the server left cost out, the form does not show or send it,
  // so saving keeps the stored cost.
  const costHidden = !!initial && initial.costPrice == null;
  const [form, setForm] = useState<VariantFormData>({
    sku: initial?.sku ?? '',
    size: initial?.size ?? '',
    color: initial?.color ?? '',
    costPrice: initial?.costPrice ?? 0,
    sellingPrice: initial?.sellingPrice ?? 0,
    mrp: initial?.mrp,
  });

  useEffect(() => {
    if (initial) {
      setForm({
        sku: initial.sku,
        size: initial.size ?? '',
        color: initial.color ?? '',
        costPrice: initial.costPrice ?? null,
        sellingPrice: initial.sellingPrice,
        mrp: initial.mrp,
      });
    }
  }, [initial]);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    await onSubmit({
      ...form,
      costPrice: costHidden ? null : form.costPrice,
      size: form.size || undefined,
      color: form.color || undefined,
      mrp: form.mrp ?? undefined,
    });
  };

  return (
    <form onSubmit={handleSubmit} style={{ display: 'flex', flexDirection: 'column', gap: '16px' }}>
      {error && (
        <div
          style={{
            background: 'var(--rs-danger-bg)',
            border: '1px solid var(--rs-danger)',
            color: 'var(--rs-danger)',
            padding: '10px 14px',
            borderRadius: 'var(--rs-radius)',
            fontSize: '13px',
          }}
        >
          {error}
        </div>
      )}

      <div>
        <label style={labelStyle}>
          SKU <span style={{ color: 'var(--rs-danger)' }}>*</span>
        </label>
        <input
          type="text"
          value={form.sku}
          onChange={(e) => setForm((f) => ({ ...f, sku: e.target.value.toUpperCase() }))}
          placeholder="e.g. KURTI-001-RED-M"
          maxLength={100}
          required
          style={{ ...inputStyle, fontFamily: 'monospace' }}
        />
        <p style={{ fontSize: '11px', color: 'var(--rs-neutral-600)', margin: '4px 0 0 0' }}>
          Letters, numbers, hyphens, underscores only. Must be unique.
        </p>
      </div>

      <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '16px' }}>
        <div>
          <label style={labelStyle}>Size</label>
          <input
            type="text"
            value={form.size}
            onChange={(e) => setForm((f) => ({ ...f, size: e.target.value }))}
            placeholder="e.g. S, M, L, XL"
            maxLength={50}
            style={inputStyle}
          />
        </div>
        <div>
          <label style={labelStyle}>Color</label>
          <input
            type="text"
            value={form.color}
            onChange={(e) => setForm((f) => ({ ...f, color: e.target.value }))}
            placeholder="e.g. Red, Blue, Black"
            maxLength={50}
            style={inputStyle}
          />
        </div>
      </div>

      <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '16px' }}>
        <div>
          <label style={labelStyle}>
            Cost Price (₹) {!costHidden && <span style={{ color: 'var(--rs-danger)' }}>*</span>}
          </label>
          {costHidden ? (
            <div data-testid="cost-hidden" style={{ ...inputStyle, color: 'var(--rs-neutral-600)', background: 'var(--rs-neutral-100)' }}>
              Hidden. The saved cost is kept.
            </div>
          ) : (
            <input
              type="number"
              value={form.costPrice ?? 0}
              onChange={(e) => setForm((f) => ({ ...f, costPrice: parseFloat(e.target.value) || 0 }))}
              min={0}
              step="0.01"
              required
              style={inputStyle}
            />
          )}
        </div>
        <div>
          <label style={labelStyle}>
            Selling Price (₹) <span style={{ color: 'var(--rs-danger)' }}>*</span>
          </label>
          <input
            type="number"
            value={form.sellingPrice}
            onChange={(e) => setForm((f) => ({ ...f, sellingPrice: parseFloat(e.target.value) || 0 }))}
            min={0}
            step="0.01"
            required
            style={inputStyle}
          />
        </div>
      </div>

      <div>
        <label style={labelStyle}>MRP (Rs.)</label>
        <input
          type="number"
          value={form.mrp ?? ""}
          onChange={(e) => {
            const v = e.target.value;
            setForm((f) => ({ ...f, mrp: v === "" ? undefined : parseFloat(v) }));
          }}
          min={0}
          step="0.01"
          placeholder="Optional - leave blank if not printed"
          style={inputStyle}
        />
        <p style={{ fontSize: "11px", color: "var(--rs-neutral-600)", margin: "4px 0 0 0" }}>
          Printed retail price. May differ from selling price.
        </p>
      </div>

      <div style={{ display: 'flex', gap: '12px', justifyContent: 'flex-end', paddingTop: '8px' }}>
        <button
          type="button"
          onClick={onCancel}
          style={{
            padding: '8px 16px',
            fontSize: '13px',
            border: '1px solid var(--rs-neutral-300)',
            borderRadius: 'var(--rs-radius)',
            color: 'var(--rs-neutral-900)',
            background: 'var(--rs-white)',
            cursor: 'pointer',
          }}
        >
          Cancel
        </button>
        <button
          type="submit"
          disabled={loading}
          style={{
            padding: '8px 16px',
            fontSize: '13px',
            border: 'none',
            borderRadius: 'var(--rs-radius)',
            color: 'var(--rs-white)',
            background: 'var(--rs-primary)',
            cursor: loading ? 'not-allowed' : 'pointer',
            opacity: loading ? 0.6 : 1,
          }}
        >
          {loading ? 'Saving...' : initial ? 'Update Variant' : 'Add Variant'}
        </button>
      </div>
    </form>
  );
}
