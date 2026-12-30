// src/pages/purchaseOrders/GoodsReceiptFormPage.tsx
// Phase 9 — Receive goods against an Approved purchase order (full or partial).
// Phase 10 UI/UX: colors switched to design tokens. Logic unchanged.

import { useEffect, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { purchaseOrderService } from '../../services/purchaseOrders/purchaseOrderService';
import { goodsReceiptService } from '../../services/purchaseOrders/goodsReceiptService';
import type { PurchaseOrderDetail } from '../../types/purchaseOrder';
import type { GoodsReceiptLineItemInput } from '../../types/goodsReceipt';
import { inUnit } from '../../services/units/unitCount';
import { parsePlace, placeValue, stockPlacesService } from '../../services/stock/stockPlacesService';
import type { StockPlace } from '../../types/stockPlaces';

interface ReceiptLineState extends GoodsReceiptLineItemInput {
  sku: string;
  pendingQuantity: number;
  include: boolean;
  // W2 slice 4b: the unit the PO line was ordered in (quantities stay in the base unit).
  orderedUnitCode?: string | null;
  orderedUnitFactor?: number | null;
}

export default function GoodsReceiptFormPage() {
  const { purchaseOrderId } = useParams<{ purchaseOrderId: string }>();
  const navigate = useNavigate();

  const [po, setPo]             = useState<PurchaseOrderDetail | null>(null);
  const [receivedDate, setReceivedDate] = useState(new Date().toISOString().split('T')[0]);
  const [remarks, setRemarks]   = useState('');
  const [lines, setLines]       = useState<ReceiptLineState[]>([]);
  // W3 slice 1 (GAP-W2-009): where the goods are received. Empty list = no shops (C4 behaviour).
  const [places, setPlaces]     = useState<StockPlace[]>([]);
  const [placeChoice, setPlaceChoice] = useState('');

  const [loading, setLoading]       = useState(true);
  const [submitting, setSubmitting] = useState(false);
  const [error, setError]           = useState<string | null>(null);

  useEffect(() => {
    if (!purchaseOrderId) return;
    purchaseOrderService.getById(purchaseOrderId)
      .then(detail => {
        if (detail.status !== 'Approved') {
          setError('Goods can only be received against an approved purchase order.');
        }
        setPo(detail);
        setLines(
          detail.lineItems
            .filter(li => li.pendingQuantity > 0)
            .map(li => ({
              purchaseOrderLineItemId: li.purchaseOrderLineItemId,
              sku: li.sku,
              pendingQuantity: li.pendingQuantity,
              receivedQuantity: li.pendingQuantity,
              freeQuantity: 0,
              actualCostPrice: li.expectedCostPrice,
              qualityRemarks: undefined,
              include: true,
              orderedUnitCode: li.enteredUnitCode,
              orderedUnitFactor: li.enteredUnitFactor,
            }))
        );
      })
      .catch(() => setError('Purchase order not found.'))
      .finally(() => setLoading(false));
  }, [purchaseOrderId]);

  useEffect(() => {
    let active = true;
    stockPlacesService.places()
      .then(({ data }) => {
        if (!active) return;
        setPlaces(data);
        const main = data.find(p => p.isDefault) ?? data[0];
        if (main) setPlaceChoice(placeValue(main));
      })
      .catch(() => { /* no places: the server uses the main place or C4 behaviour */ });
    return () => { active = false; };
  }, []);

  const updateLine = (index: number, patch: Partial<ReceiptLineState>) => {
    setLines(prev => prev.map((line, i) => (i === index ? { ...line, ...patch } : line)));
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

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError(null);

    const selected = lines.filter(l => l.include);
    if (selected.length === 0) { setError('Include at least one line item to receive.'); return; }
    for (const line of selected) {
      if (line.receivedQuantity <= 0) { setError(`Received quantity for ${line.sku} must be greater than zero.`); return; }
      if (line.receivedQuantity > line.pendingQuantity) { setError(`Received quantity for ${line.sku} exceeds the pending quantity (${line.pendingQuantity}).`); return; }
      if (line.actualCostPrice <= 0) { setError(`Actual cost for ${line.sku} must be greater than zero.`); return; }
      if (!Number.isInteger(line.freeQuantity ?? 0) || (line.freeQuantity ?? 0) < 0) { setError(`Free quantity for ${line.sku} must be a whole number, zero or more.`); return; }
    }

    const place = parsePlace(placeChoice);
    setSubmitting(true);
    try {
      const result = await goodsReceiptService.create(purchaseOrderId!, {
        receivedDate,
        remarks: remarks.trim() || undefined,
        receivingKind: place?.kind,
        receivingLocationId: place?.locationId,
        lineItems: selected.map(l => ({
          purchaseOrderLineItemId: l.purchaseOrderLineItemId,
          receivedQuantity: l.receivedQuantity,
          freeQuantity: l.freeQuantity || 0,
          actualCostPrice: l.actualCostPrice,
          qualityRemarks: l.qualityRemarks,
        })),
      });
      navigate(`/purchase-orders/${result.purchaseOrderId}`);
    } catch (err: any) {
      setError(err?.response?.data?.error ?? 'Failed to record goods receipt.');
    } finally {
      setSubmitting(false);
    }
  };

  if (loading) return <div style={{ padding: '32px', color: 'var(--rs-neutral-600)' }}>Loading…</div>;
  if (!po) return <div style={{ padding: '32px', color: 'var(--rs-danger)' }}>{error ?? 'Purchase order not found.'}</div>;

  return (
    <div style={{ padding: '32px', maxWidth: '820px' }}>
      <button
        onClick={() => navigate(`/purchase-orders/${purchaseOrderId}`)}
        style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', background: 'none', border: 'none', cursor: 'pointer', padding: 0, marginBottom: '16px' }}
      >
        ← Back to {po.poNumber}
      </button>
      <h2 style={{ fontSize: '22px', fontWeight: '600', color: 'var(--rs-neutral-900)', margin: '0 0 4px 0' }}>
        Receive Goods
      </h2>
      <p style={{ fontSize: '14px', color: 'var(--rs-neutral-600)', margin: '0 0 24px 0' }}>
        Against {po.poNumber} · {po.supplierName}
      </p>

      {error && (
        <div style={{ background: 'var(--rs-danger-bg)', border: '1px solid var(--rs-danger)', borderRadius: 'var(--rs-radius)', padding: '12px 16px', color: 'var(--rs-danger)', marginBottom: '16px' }}>
          {error}
        </div>
      )}

      {lines.length === 0 && !error && (
        <div style={{ background: 'var(--rs-success-bg)', border: '1px solid var(--rs-success)', borderRadius: 'var(--rs-radius)', padding: '16px', color: 'var(--rs-success)' }}>
          All line items on this purchase order have already been fully received.
        </div>
      )}

      {lines.length > 0 && (
        <form onSubmit={handleSubmit} style={{ background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: '24px' }}>

          <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '16px', marginBottom: '20px' }}>
            <div>
              <label style={labelStyle}>Received date <span style={{ color: 'var(--rs-danger)' }}>*</span></label>
              <input type="date" max={new Date().toISOString().split('T')[0]} value={receivedDate} onChange={e => setReceivedDate(e.target.value)} style={inputStyle} />
            </div>
            <div>
              <label style={labelStyle}>Remarks <span style={{ color: 'var(--rs-neutral-600)', fontWeight: 'normal' }}>(optional)</span></label>
              <input type="text" maxLength={500} value={remarks} onChange={e => setRemarks(e.target.value)} style={inputStyle} />
            </div>
          </div>

          {places.length > 0 && (
            <div style={{ marginBottom: '20px' }}>
              <label htmlFor="receiving-place" style={labelStyle}>Receive at <span style={{ color: 'var(--rs-danger)' }}>*</span></label>
              <select id="receiving-place" value={placeChoice} onChange={e => setPlaceChoice(e.target.value)} style={inputStyle}>
                {places.map(p => (
                  <option key={placeValue(p)} value={placeValue(p)}>{p.label}{p.isDefault ? ' (main)' : ''}</option>
                ))}
              </select>
              <div style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', marginTop: '4px' }}>
                Stock is added at this shop or godown. You need stock permission for its shop.
              </div>
            </div>
          )}

          <p style={{ fontSize: '13px', fontWeight: '600', color: 'var(--rs-primary)', textTransform: 'uppercase', letterSpacing: '0.05em', borderBottom: '1px solid var(--rs-neutral-300)', paddingBottom: '8px', marginBottom: '16px' }}>
            Line Items
          </p>

          {/* P3 (productization): column names above the boxes (before, only a tooltip said what each box was). */}
          <div className="rms-grn-head" aria-hidden="true" style={{ display: 'grid', gridTemplateColumns: '16px 2fr 1fr 0.8fr 1fr 1fr', gap: '10px', marginBottom: '6px' }}>
            <span /><span>Item</span><span>Received now</span><span>Free</span><span>Cost per unit ₹</span><span>Quality remarks</span>
          </div>
          {lines.map((line, i) => (
            <div key={line.purchaseOrderLineItemId} style={{ display: 'grid', gridTemplateColumns: 'auto 2fr 1fr 0.8fr 1fr 1fr', gap: '10px', alignItems: 'center', marginBottom: '12px', opacity: line.include ? 1 : 0.5 }}>
              <input
                type="checkbox"
                checked={line.include}
                aria-label={`Receive ${line.sku}`}
                onChange={e => updateLine(i, { include: e.target.checked })}
                style={{ width: '16px', height: '16px', accentColor: 'var(--rs-primary)' }}
              />
              <div style={{ fontSize: '13px', color: 'var(--rs-neutral-900)', fontFamily: 'monospace' }}>
                {line.sku}
                <div style={{ fontSize: '11px', color: 'var(--rs-neutral-600)', fontFamily: 'inherit' }}>Pending: {line.pendingQuantity}</div>
                {inUnit(line.receivedQuantity, line.orderedUnitCode, line.orderedUnitFactor) && (
                  <div style={{ fontSize: '11px', color: 'var(--rs-neutral-600)', fontFamily: 'inherit' }} data-testid={`received-in-unit-${line.sku}`}>
                    = {inUnit(line.receivedQuantity, line.orderedUnitCode, line.orderedUnitFactor)}
                  </div>
                )}
              </div>
              <input
                type="number" min={1} max={line.pendingQuantity} value={line.receivedQuantity}
                disabled={!line.include}
                onChange={e => updateLine(i, { receivedQuantity: Number(e.target.value) })}
                style={inputStyle}
                title="Received quantity"
                aria-label={`Received now ${line.sku}`}
              />
              {/* W3 slice 3: free units (need the free-goods costing rule; refused while it is not set). */}
              <input
                type="number" min={0} step={1} value={line.freeQuantity ?? 0}
                disabled={!line.include}
                onChange={e => updateLine(i, { freeQuantity: Number(e.target.value) })}
                style={inputStyle}
                title="Free quantity"
                aria-label={`Free ${line.sku}`}
              />
              <input
                type="number" min={0.01} step={0.01} value={line.actualCostPrice}
                disabled={!line.include}
                onChange={e => updateLine(i, { actualCostPrice: Number(e.target.value) })}
                style={inputStyle}
                title="Actual cost price (₹)"
                aria-label={`Cost per unit ${line.sku}`}
              />
              <input
                type="text" maxLength={500} value={line.qualityRemarks ?? ''}
                disabled={!line.include}
                onChange={e => updateLine(i, { qualityRemarks: e.target.value || undefined })}
                placeholder="Quality remarks"
                style={inputStyle}
              />
            </div>
          ))}

          <div style={{ display: 'flex', justifyContent: 'flex-end', gap: '10px', marginTop: '20px' }}>
            <button
              type="button"
              onClick={() => navigate(`/purchase-orders/${purchaseOrderId}`)}
              style={{ padding: '10px 20px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', background: 'var(--rs-white)', fontSize: '14px', cursor: 'pointer', color: 'var(--rs-neutral-900)' }}
            >
              Cancel
            </button>
            <button
              type="submit"
              disabled={submitting}
              style={{ padding: '10px 20px', border: 'none', borderRadius: 'var(--rs-radius)', background: 'var(--rs-primary)', color: 'var(--rs-white)', fontSize: '14px', fontWeight: '500', cursor: submitting ? 'not-allowed' : 'pointer', opacity: submitting ? 0.6 : 1 }}
            >
              {submitting ? 'Posting…' : 'Post Goods Receipt'}
            </button>
          </div>
        </form>
      )}
    </div>
  );
}