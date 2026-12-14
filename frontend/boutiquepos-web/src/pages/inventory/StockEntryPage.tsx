// Phase 8 change: added optional supplier dropdown.
// Supplier selection is not required; existing behaviour is fully preserved.
// SupplierId is passed through to the API when selected.
// Phase 10 UI/UX: colors switched to design tokens; fields grouped into
// labeled sections. All logic and validation unchanged.

import { useEffect, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { productService } from '../../services/catalog/productService';
import { variantService } from '../../services/catalog/variantService';
import { stockEntryService } from '../../services/inventory/stockEntryService';
import { supplierService } from '../../services/supplier/supplierService';
import type { AddStockEntryRequest } from '../../types/inventory';
import type { ProductVariant } from '../../types/catalog';
import type { SupplierListItem } from '../../types/supplier';

interface VariantOption {
  variantId: string;
  label: string;
  costPrice: number;
}

export default function StockEntryPage() {
  const navigate = useNavigate();
  const [variantOptions, setVariantOptions] = useState<VariantOption[]>([]);
  const [suppliers, setSuppliers]           = useState<SupplierListItem[]>([]);
  const [form, setForm] = useState<AddStockEntryRequest>({
    productVariantId: '',
    quantity: 1,
    costPrice: 0,
    referenceNumber: '',
    entryDate: new Date().toISOString().split('T')[0],
    notes: '',
    supplierId: undefined,
  });
  const [submitting, setSubmitting] = useState(false);
  const [error,   setError]   = useState<string | null>(null);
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
              costPrice: v.costPrice,
            }))
          ).catch(() => [])
        );
        const results = await Promise.all(variantPromises);
        setVariantOptions(results.flat());
      } catch {
        setError('Failed to load product variants.');
      }
    };

    const loadSuppliers = async () => {
      try {
        const data = await supplierService.getAll({ isActive: true });
        setSuppliers(data);
      } catch {
        // Non-fatal: supplier selection is optional
      }
    };

    loadVariants();
    loadSuppliers();
  }, []);

  const handleChange = (
    e: React.ChangeEvent<HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement>
  ) => {
    const { name, value } = e.target;
    if (name === 'productVariantId') {
      const selected = variantOptions.find(v => v.variantId === value);
      setForm(prev => ({
        ...prev,
        productVariantId: value,
        costPrice: selected ? selected.costPrice : prev.costPrice,
      }));
    } else if (name === 'supplierId') {
      setForm(prev => ({ ...prev, supplierId: value || undefined }));
    } else {
      setForm(prev => ({
        ...prev,
        [name]: name === 'quantity' || name === 'costPrice' ? Number(value) : value,
      }));
    }
  };

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError(null);
    setSuccess(null);
    if (!form.productVariantId) { setError('Please select a product variant.'); return; }
    if (form.quantity < 1)       { setError('Quantity must be at least 1.'); return; }
    if (form.costPrice <= 0)     { setError('Cost price must be greater than zero.'); return; }
    setSubmitting(true);
    try {
      const result = await stockEntryService.addStockEntry(form);
      setSuccess(`Stock entry recorded. Updated on-hand quantity: ${result.updatedQuantityOnHand} units.`);
      setForm(prev => ({
        ...prev,
        productVariantId: '',
        quantity: 1,
        referenceNumber: '',
        notes: '',
        supplierId: undefined,
      }));
    } catch (err: any) {
      setError(err?.response?.data?.error ?? 'Failed to record stock entry.');
    } finally {
      setSubmitting(false);
    }
  };

  const inputStyle: React.CSSProperties = {
    width: '100%',
    padding: '8px 12px',
    border: '1px solid var(--rs-neutral-300)',
    borderRadius: 'var(--rs-radius)',
    fontSize: '14px',
    outline: 'none',
    boxSizing: 'border-box',
    background: 'var(--rs-white)',
    color: 'var(--rs-neutral-900)',
  };

  const labelStyle: React.CSSProperties = {
    display: 'block',
    fontSize: '13px',
    fontWeight: '500',
    color: 'var(--rs-neutral-900)',
    marginBottom: '6px',
  };

  const sectionLabelStyle: React.CSSProperties = {
    fontSize: '11px',
    fontWeight: 600,
    color: 'var(--rs-neutral-600)',
    textTransform: 'uppercase',
    letterSpacing: '0.04em',
    margin: '0 0 12px 0',
  };

  return (
    <div style={{ padding: '32px', maxWidth: '640px' }}>
      <button
        onClick={() => navigate('/inventory')}
        style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', background: 'none', border: 'none', cursor: 'pointer', padding: 0, marginBottom: '16px' }}
      >
        ← Back to inventory
      </button>
      <h2 style={{ fontSize: '22px', fontWeight: '600', color: 'var(--rs-neutral-900)', margin: '0 0 24px 0' }}>Stock Entry</h2>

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

        {/* Section: Item */}
        <p style={sectionLabelStyle}>Item</p>
        <div style={{ marginBottom: '20px' }}>
          <label style={labelStyle}>Product variant <span style={{ color: 'var(--rs-danger)' }}>*</span></label>
          <select name="productVariantId" value={form.productVariantId} onChange={handleChange} style={inputStyle}>
            <option value="">— Select a variant —</option>
            {variantOptions.map(v => (
              <option key={v.variantId} value={v.variantId}>{v.label}</option>
            ))}
          </select>
          {variantOptions.length === 0 && (
            <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', margin: '4px 0 0 0' }}>
              Loading variants… If empty, add products and variants first.
            </p>
          )}
        </div>

        {/* Section: Quantity & Cost */}
        <p style={sectionLabelStyle}>Quantity &amp; Cost</p>
        <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '16px', marginBottom: '20px' }}>
          <div>
            <label style={labelStyle}>Quantity <span style={{ color: 'var(--rs-danger)' }}>*</span></label>
            <input type="number" name="quantity" min={1} value={form.quantity} onChange={handleChange} style={inputStyle} />
          </div>
          <div>
            <label style={labelStyle}>Cost price (₹) <span style={{ color: 'var(--rs-danger)' }}>*</span></label>
            <input type="number" name="costPrice" min={0.01} step={0.01} value={form.costPrice} onChange={handleChange} style={inputStyle} />
          </div>
        </div>

        {/* Section: Reference */}
        <p style={sectionLabelStyle}>Reference</p>
        <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '16px', marginBottom: '20px' }}>
          <div>
            <label style={labelStyle}>Entry date <span style={{ color: 'var(--rs-danger)' }}>*</span></label>
            <input type="date" name="entryDate" value={form.entryDate} max={new Date().toISOString().split('T')[0]} onChange={handleChange} style={inputStyle} />
          </div>
          <div>
            <label style={labelStyle}>Reference number</label>
            <input type="text" name="referenceNumber" maxLength={100} value={form.referenceNumber} onChange={handleChange} placeholder="PO-2024-001" style={inputStyle} />
          </div>
        </div>

        {/* Phase 8 — Supplier (optional) */}
        <div style={{ marginBottom: '20px' }}>
          <label style={labelStyle}>
            Supplier <span style={{ color: 'var(--rs-neutral-600)', fontWeight: 'normal' }}>(optional)</span>
          </label>
          <select name="supplierId" value={form.supplierId ?? ''} onChange={handleChange} style={inputStyle}>
            <option value="">— No supplier —</option>
            {suppliers.map(s => (
              <option key={s.supplierId} value={s.supplierId}>
                {s.name} ({s.supplierCode}){s.isPreferred ? ' ★' : ''}
              </option>
            ))}
          </select>
          {suppliers.length === 0 && (
            <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', margin: '4px 0 0 0' }}>
              No active suppliers found. <a href="/suppliers" style={{ color: 'var(--rs-primary)' }}>Add a supplier</a> to link stock entries.
            </p>
          )}
        </div>

        {/* Section: Notes */}
        <p style={sectionLabelStyle}>Notes</p>
        <div style={{ marginBottom: '24px' }}>
          <textarea name="notes" maxLength={500} value={form.notes} onChange={handleChange} rows={3} style={{ ...inputStyle, resize: 'vertical' }} />
        </div>

        <div style={{ display: 'flex', justifyContent: 'flex-end', gap: '12px', paddingTop: '16px', borderTop: '1px solid var(--rs-neutral-300)' }}>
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
            {submitting ? 'Saving...' : 'Record stock entry'}
          </button>
        </div>
      </form>
    </div>
  );
}