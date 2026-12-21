// src/pages/purchaseOrders/PurchaseOrderFormPage.tsx
// Phase 9 — Create/edit purchase order with dynamic line items.
// Edit mode allowed only for Draft POs (enforced server-side too).
// Phase 10 UI/UX: colors switched to design tokens. Logic unchanged.

import { useEffect, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import VariantPicker, { variantLabel } from '../../components/catalog/VariantPicker';
import ItemUnitSelect from '../../components/catalog/ItemUnitSelect';
import { variantService } from '../../services/catalog/variantService';
import { supplierService } from '../../services/supplier/supplierService';
import { purchaseOrderService } from '../../services/purchaseOrders/purchaseOrderService';
import type { SellableProductSearchResult } from '../../types/billing';
import type { SupplierListItem } from '../../types/supplier';
import type { PurchaseOrderFormData, PurchaseOrderLineItemInput } from '../../types/purchaseOrder';



// W1 slice 6c: a line on screen also keeps the item's product (to load its units), the factor of the
// chosen unit (for the total) and, when editing, the unit to choose again. These are not sent.
type FormLine = PurchaseOrderLineItemInput & {
  productId?: string;
  unitFactor?: number;
  restore?: { code: string; quantity: number };
};

const emptyLine = (): FormLine => ({
  productVariantId: '',
  orderedQuantity: 1,
  expectedCostPrice: 0,
  expectedDeliveryDate: undefined,
});

export default function PurchaseOrderFormPage() {
  const { purchaseOrderId } = useParams<{ purchaseOrderId: string }>();
  const isEdit = Boolean(purchaseOrderId);
  const navigate = useNavigate();

    const [labels, setLabels] = useState<Record<string, string>>({}); // variant id -> text to show
  const [suppliers, setSuppliers]           = useState<SupplierListItem[]>([]);

  const [supplierId, setSupplierId]                   = useState('');
  const [orderDate, setOrderDate]                     = useState(new Date().toISOString().split('T')[0]);
  const [expectedDeliveryDate, setExpectedDeliveryDate] = useState('');
  const [remarks, setRemarks]                         = useState('');
  const [lineItems, setLineItems]                     = useState<FormLine[]>([emptyLine()]);

  const [loading, setLoading]       = useState(isEdit);
  const [submitting, setSubmitting] = useState(false);
  const [error, setError]           = useState<string | null>(null);

  useEffect(() => {
    

    const loadSuppliers = async () => {
      try {
        const data = await supplierService.getAll({ isActive: true });
        setSuppliers(data);
      } catch {
        setError(prev => prev ?? 'Failed to load suppliers.');
      }
    };

  
    loadSuppliers();
  }, []);

  useEffect(() => {
    if (!isEdit || !purchaseOrderId) return;
    purchaseOrderService.getById(purchaseOrderId)
      .then(po => {
        if (po.status !== 'Draft') {
          setError('Only draft purchase orders can be edited.');
          return;
        }
        setSupplierId(po.supplierId);
        setOrderDate(po.orderDate);
        setExpectedDeliveryDate(po.expectedDeliveryDate ?? '');
        setRemarks(po.remarks ?? '');
                setLabels(Object.fromEntries(po.lineItems.map(li => [li.productVariantId, li.sku])));
        setLineItems(po.lineItems.map(li => ({
          productVariantId: li.productVariantId,
          productId: li.productId,
          orderedQuantity: li.orderedQuantity, // base unit until the saved unit is chosen again
          restore: li.enteredUnitCode && li.enteredQuantity != null
            ? { code: li.enteredUnitCode, quantity: li.enteredQuantity }
            : undefined,
          expectedCostPrice: li.expectedCostPrice,
          expectedDeliveryDate: li.expectedDeliveryDate,
        })));
      })
      .catch(() => setError('Purchase order not found.'))
      .finally(() => setLoading(false));
  }, [isEdit, purchaseOrderId]);

  const updateLine = (index: number, patch: Partial<FormLine>) => {
    setLineItems(prev => prev.map((line, i) => (i === index ? { ...line, ...patch } : line)));
  };

   const handleVariantSelect = async (index: number, variant: SellableProductSearchResult) => {
    const id = variant.productVariantId;
    setLabels(prev => ({ ...prev, [id]: variantLabel(variant) }));
    updateLine(index, {
      productVariantId: id, productId: variant.productId, unitId: undefined, unitFactor: undefined, restore: undefined,
      expectedCostPrice: 0, // 0 cannot be saved
    });
    try {
      const { data } = await variantService.getById(variant.productId, id);
      // Fill the last cost, unless the user already chose another item or typed a cost.
      setLineItems(prev => prev.map((line, i) =>
        i === index && line.productVariantId === id && line.expectedCostPrice === 0
          ? { ...line, expectedCostPrice: data.costPrice ?? 0 } // W2 slice 3: null = cost hidden
          : line));
    } catch {
      setError('The last cost price could not be loaded. Please enter it.');
    }
  };

  const addLine    = () => setLineItems(prev => [...prev, emptyLine()]);
  const removeLine = (index: number) => setLineItems(prev => prev.filter((_, i) => i !== index));

  // Cost is per base unit, so a quantity in another unit is multiplied by its factor.
  const total = lineItems.reduce(
    (sum, l) => sum + l.orderedQuantity * (l.unitId ? l.unitFactor ?? 0 : 1) * l.expectedCostPrice, 0);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError(null);

    if (!supplierId) { setError('Please select a supplier.'); return; }
    if (lineItems.length === 0) { setError('Add at least one line item.'); return; }
    for (const line of lineItems) {
      if (!line.productVariantId) { setError('Every line item needs a product variant.'); return; }
      if (line.orderedQuantity <= 0) { setError('Ordered quantity must be greater than zero.'); return; }
      if (line.expectedCostPrice <= 0) { setError('Expected cost price must be greater than zero.'); return; }
    }

    const payload: PurchaseOrderFormData = {
      supplierId,
      orderDate,
      expectedDeliveryDate: expectedDeliveryDate || undefined,
      remarks: remarks.trim() || undefined,
      // W1 slice 6c: with another unit, the typed quantity goes as enteredQuantity; the server converts it.
      lineItems: lineItems.map(({ productId: _p, unitFactor: _f, restore: _r, ...line }) =>
        line.unitId
          ? { ...line, enteredQuantity: line.orderedQuantity, orderedQuantity: 0 }
          : { ...line, unitId: undefined, enteredQuantity: undefined }),
    };

    setSubmitting(true);
    try {
      if (isEdit && purchaseOrderId) {
        await purchaseOrderService.update(purchaseOrderId, payload);
        navigate(`/purchase-orders/${purchaseOrderId}`);
      } else {
        const created = await purchaseOrderService.create(payload);
        navigate(`/purchase-orders/${created.purchaseOrderId}`);
      }
    } catch (err: any) {
      setError(err?.response?.data?.error ?? 'Failed to save purchase order.');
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

  if (loading) return <div style={{ padding: '32px', color: 'var(--rs-neutral-600)' }}>Loading purchase order…</div>;

  return (
    <div style={{ padding: '32px', maxWidth: '900px' }}>
      <button
        onClick={() => navigate('/purchase-orders')}
        style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', background: 'none', border: 'none', cursor: 'pointer', padding: 0, marginBottom: '16px' }}
      >
        ← Back to purchase orders
      </button>
      <h2 style={{ fontSize: '22px', fontWeight: '600', color: 'var(--rs-neutral-900)', margin: '0 0 24px 0' }}>
        {isEdit ? 'Edit Purchase Order' : 'New Purchase Order'}
      </h2>

      {error && (
        <div style={{ background: 'var(--rs-danger-bg)', border: '1px solid var(--rs-danger)', borderRadius: 'var(--rs-radius)', padding: '12px 16px', color: 'var(--rs-danger)', marginBottom: '16px' }}>
          {error}
        </div>
      )}

      <form onSubmit={handleSubmit} style={{ background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: '24px' }}>

        <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '16px', marginBottom: '16px' }}>
          <div>
            <label style={labelStyle}>Supplier <span style={{ color: 'var(--rs-danger)' }}>*</span></label>
            <select value={supplierId} onChange={e => setSupplierId(e.target.value)} style={inputStyle}>
              <option value="">— Select a supplier —</option>
              {suppliers.map(s => (
                <option key={s.supplierId} value={s.supplierId}>
                  {s.name} ({s.supplierCode}){s.isPreferred ? ' ★' : ''}
                </option>
              ))}
            </select>
          </div>
          <div>
            <label style={labelStyle}>Order date <span style={{ color: 'var(--rs-danger)' }}>*</span></label>
            <input type="date" value={orderDate} onChange={e => setOrderDate(e.target.value)} style={inputStyle} />
          </div>
        </div>

        <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '16px', marginBottom: '20px' }}>
          <div>
            <label style={labelStyle}>Expected delivery date <span style={{ color: 'var(--rs-neutral-600)', fontWeight: 'normal' }}>(optional)</span></label>
            <input type="date" min={orderDate} value={expectedDeliveryDate} onChange={e => setExpectedDeliveryDate(e.target.value)} style={inputStyle} />
          </div>
          <div>
            <label style={labelStyle}>Remarks <span style={{ color: 'var(--rs-neutral-600)', fontWeight: 'normal' }}>(optional)</span></label>
            <input type="text" maxLength={1000} value={remarks} onChange={e => setRemarks(e.target.value)} style={inputStyle} />
          </div>
        </div>

        {/* ── Line items ── */}
        <p style={{ fontSize: '13px', fontWeight: '600', color: 'var(--rs-primary)', textTransform: 'uppercase', letterSpacing: '0.05em', borderBottom: '1px solid var(--rs-neutral-300)', paddingBottom: '8px', marginBottom: '16px' }}>
          Line Items
        </p>

        {lineItems.map((line, i) => (
          // W1 slice 6c: minimum widths, so on a phone the line scrolls sideways instead of squeezing the item name.
          <div key={i} style={{ display: 'grid', gridTemplateColumns: 'minmax(220px, 2fr) minmax(130px, 1fr) minmax(110px, 1fr) auto', gap: '10px', alignItems: 'start', marginBottom: '12px', overflowX: 'auto' }}>
            <div>
              {i === 0 && <label style={labelStyle}>Product variant</label>}
                            <VariantPicker
                selectedLabel={line.productVariantId ? labels[line.productVariantId] ?? 'Item' : ''}
                onSelect={variant => handleVariantSelect(i, variant)}
                onClear={() => updateLine(i, { productVariantId: '', expectedCostPrice: 0 })}
              />
            </div>
            <div>
              {i === 0 && <label style={labelStyle}>Ordered qty</label>}
              <input
                type="number" min={line.unitId ? 0 : 1} step={line.unitId ? 'any' : 1} value={line.orderedQuantity}
                onChange={e => updateLine(i, { orderedQuantity: Number(e.target.value) })}
                style={inputStyle}
              />
              <ItemUnitSelect
                productId={line.productId}
                variantId={line.productVariantId}
                value={line.unitId ?? ''}
                quantity={line.orderedQuantity}
                restore={line.restore}
                onChange={(unit, quantity) => updateLine(i, {
                  unitId: unit?.unitId,
                  unitFactor: unit?.factor,
                  restore: undefined,
                  ...(quantity !== undefined ? { orderedQuantity: quantity } : {}),
                })}
              />
            </div>
            <div>
              {i === 0 && <label style={labelStyle}>Expected cost (₹)</label>}
              <input
                type="number" min={0.01} step={0.01} value={line.expectedCostPrice}
                onChange={e => updateLine(i, { expectedCostPrice: Number(e.target.value) })}
                style={inputStyle}
              />
            </div>
            <button
              type="button"
              onClick={() => removeLine(i)}
              disabled={lineItems.length === 1}
              style={{ padding: '8px 10px', border: '1px solid var(--rs-danger)', borderRadius: 'var(--rs-radius)', background: 'var(--rs-white)', color: 'var(--rs-danger)', cursor: lineItems.length === 1 ? 'not-allowed' : 'pointer', opacity: lineItems.length === 1 ? 0.4 : 1 }}
            >
              ✕
            </button>
          </div>
        ))}

        <button
          type="button"
          onClick={addLine}
          style={{ padding: '6px 14px', border: '1px dashed var(--rs-primary)', borderRadius: 'var(--rs-radius)', background: 'var(--rs-primary-tint)', color: 'var(--rs-primary)', fontSize: '13px', cursor: 'pointer', marginBottom: '20px' }}
        >
          + Add line item
        </button>

        <div style={{ display: 'flex', justifyContent: 'flex-end', fontSize: '14px', color: 'var(--rs-neutral-900)', marginBottom: '20px' }}>
          <span style={{ marginRight: '8px', color: 'var(--rs-neutral-600)' }}>Total expected cost:</span>
          <strong>₹{total.toLocaleString('en-IN', { minimumFractionDigits: 2 })}</strong>
        </div>

        <div style={{ display: 'flex', justifyContent: 'flex-end', gap: '10px' }}>
          <button
            type="button"
            onClick={() => navigate('/purchase-orders')}
            style={{ padding: '10px 20px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', background: 'var(--rs-white)', fontSize: '14px', cursor: 'pointer', color: 'var(--rs-neutral-900)' }}
          >
            Cancel
          </button>
          <button
            type="submit"
            disabled={submitting}
            style={{ padding: '10px 20px', border: 'none', borderRadius: 'var(--rs-radius)', background: 'var(--rs-primary)', color: 'var(--rs-white)', fontSize: '14px', fontWeight: '500', cursor: submitting ? 'not-allowed' : 'pointer', opacity: submitting ? 0.6 : 1 }}
          >
            {submitting ? 'Saving…' : isEdit ? 'Save Changes' : 'Create Draft Purchase Order'}
          </button>
        </div>
      </form>
    </div>
  );
}