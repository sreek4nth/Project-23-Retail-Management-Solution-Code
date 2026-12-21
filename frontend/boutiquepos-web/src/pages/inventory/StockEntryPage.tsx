// Phase 8 change: added optional supplier dropdown.
// Supplier selection is not required; existing behaviour is fully preserved.
// SupplierId is passed through to the API when selected.
// Phase 10 UI/UX: colors switched to design tokens; fields grouped into
// labeled sections. All logic and validation unchanged.

import { useEffect, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import VariantPicker, { variantLabel } from '../../components/catalog/VariantPicker';
import ItemUnitSelect from '../../components/catalog/ItemUnitSelect';
import { variantService } from '../../services/catalog/variantService';
import { stockEntryService } from '../../services/inventory/stockEntryService';
import { supplierService } from '../../services/supplier/supplierService';
import type { AddStockEntryRequest } from '../../types/inventory';
import type { SellableProductSearchResult } from '../../types/billing';
import type { SupplierListItem } from '../../types/supplier';



export default function StockEntryPage() {
  const navigate = useNavigate();
    const [selectedLabel, setSelectedLabel] = useState('');
  // W1 slice 6c: product of the chosen item (to load its units) and the unit typed in ('' = base unit).
  const [productId, setProductId] = useState('');
  const [unitId, setUnitId] = useState('');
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
   

    const loadSuppliers = async () => {
      try {
        const data = await supplierService.getAll({ isActive: true });
        setSuppliers(data);
      } catch {
        // Non-fatal: supplier selection is optional
      }
    };

    loadSuppliers();
  }, []);

  const handleChange = (
    e: React.ChangeEvent<HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement>
  ) => {
    const { name, value } = e.target;
        if (name === 'supplierId') {
      setForm(prev => ({ ...prev, supplierId: value || undefined }));
    } else {
      setForm(prev => ({
        ...prev,
        [name]: name === 'quantity' || name === 'costPrice' ? Number(value) : value,
      }));
    }
  };

  const handleVariantSelect = async (variant: SellableProductSearchResult) => {
    const id = variant.productVariantId;
    setSelectedLabel(variantLabel(variant));
    setProductId(variant.productId);
    setUnitId('');
    setForm(prev => ({ ...prev, productVariantId: id, costPrice: 0 })); // 0 cannot be saved
    try {
      const { data } = await variantService.getById(variant.productId, id);
      // Fill the last cost, unless the user already chose another item or typed a cost.
      setForm(prev => (prev.productVariantId === id && prev.costPrice === 0 ? { ...prev, costPrice: data.costPrice ?? 0 } : prev)); // W2 slice 3: null = cost hidden
    } catch {
      setError('The last cost price could not be loaded. Please enter it.');
    }
  };

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError(null);
    setSuccess(null);
    if (!form.productVariantId) { setError('Please select a product variant.'); return; }
    if (unitId ? !(form.quantity > 0) : form.quantity < 1) { setError(unitId ? 'Quantity must be greater than zero.' : 'Quantity must be at least 1.'); return; }
    if (form.costPrice <= 0)     { setError('Cost price must be greater than zero.'); return; }
    setSubmitting(true);
    try {
      // W1 slice 6c: with another unit, the typed quantity goes as enteredQuantity; the server converts it.
      const result = await stockEntryService.addStockEntry(
        unitId ? { ...form, unitId, enteredQuantity: form.quantity, quantity: 0 } : form,
      );
      setUnitId('');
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
                    <VariantPicker
            selectedLabel={form.productVariantId ? selectedLabel : ''}
            onSelect={handleVariantSelect}
            onClear={() => setForm(prev => ({ ...prev, productVariantId: '' }))}
          />
        </div>

        {/* Section: Quantity & Cost */}
        <p style={sectionLabelStyle}>Quantity &amp; Cost</p>
        <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '16px', marginBottom: '20px' }}>
          <div>
            <label style={labelStyle}>Quantity <span style={{ color: 'var(--rs-danger)' }}>*</span></label>
            <input type="number" name="quantity" min={unitId ? 0 : 1} step={unitId ? 'any' : 1} value={form.quantity} onChange={handleChange} style={inputStyle} />
            <ItemUnitSelect
              productId={productId}
              variantId={form.productVariantId}
              value={unitId}
              quantity={form.quantity}
              onChange={unit => setUnitId(unit?.unitId ?? '')}
            />
          </div>
          <div>
            {/* W3 slice 3 (GAP-W2-017): the cost is always per base unit, also when another unit is chosen. */}
            <label style={labelStyle}>Cost price (₹ per base unit) <span style={{ color: 'var(--rs-danger)' }}>*</span></label>
            <input type="number" name="costPrice" min={0.01} step={0.01} value={form.costPrice} onChange={handleChange} style={inputStyle} />
            {unitId && (
              <div role="note" style={{ fontSize: '12px', color: 'var(--rs-warning)', marginTop: '4px' }}>
                Enter the cost of one base unit, not of the pack you chose.
              </div>
            )}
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