// W2 slice 6a (NR-08, NR-09): make, change, copy and cancel an estimate.
// The server prices every line (selling price or chosen rate, units, tax) and saves those values;
// this page shows the saved values and sends what was typed. Only a Draft can be changed, and only
// from the version that was loaded (the server refuses older versions).
import { useEffect, useRef, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { openLines, sendToBill } from '../../services/estimates/estimateToBill';
import ProductSearchPanel from '../../components/billing/ProductSearchPanel';
import ItemUnitSelect from '../../components/catalog/ItemUnitSelect';
import { estimatesService, ESTIMATE_STATUS_TEXT } from '../../services/estimates/estimatesService';
import { settingsService } from '../../services/settings/settingsService';
import { getApiError } from '../../api/apiError';
import { useAuth } from '../../auth/useAuth';
import { useShop } from '../../shop/ShopContext';
import { quantityLabel } from '../../services/billing/quantityLabel';
import type { Estimate, EstimateLineInput } from '../../types/estimates';
import type { SellableProductSearchResult } from '../../types/billing';
import type { VariantUnit } from '../../types/units';

interface EditLine {
  productVariantId: string;
  productId: string;
  productName: string;
  sku: string;
  quantity: number;           // base unit
  unitId?: string;
  unitCode?: string;
  unitFactor?: number;
  enteredQuantity?: number;
  rateSlot?: number;
}

const inr = (n: number) => `₹${n.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`;

export function toLines(e: Estimate): EditLine[] {
  return e.lines.map((l) => ({
    productVariantId: l.productVariantId,
    productId: l.productId,
    productName: l.productName,
    sku: l.sku,
    quantity: l.quantity,
    unitId: l.unitId ?? undefined,
    unitCode: l.enteredUnitCode ?? undefined,
    unitFactor: l.enteredUnitFactor ?? undefined,
    enteredQuantity: l.enteredQuantity ?? undefined,
    rateSlot: l.rateSlot ?? undefined,
  }));
}

export function toInput(lines: EditLine[]): EstimateLineInput[] {
  return lines.map((l) => ({
    productVariantId: l.productVariantId,
    quantity: l.quantity,
    unitId: l.unitId,
    enteredQuantity: l.unitId ? l.enteredQuantity : undefined,
    rateSlot: l.rateSlot,
  }));
}

export default function EstimateEditorPage() {
  const { id } = useParams<{ id: string }>();
  const isNew = !id || id === 'new';
  const navigate = useNavigate();
  const { user } = useAuth();
  const { scope, currentShop } = useShop();
  const shopsInUse = (scope?.shops.length ?? 0) > 0;

  const [estimate, setEstimate] = useState<Estimate | null>(null);
  const [lines, setLines] = useState<EditLine[]>([]);
  const [customerName, setCustomerName] = useState('');
  const [customerPhone, setCustomerPhone] = useState('');
  const [notes, setNotes] = useState('');
  const [dirty, setDirty] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [message, setMessage] = useState<string | null>(null);
  // W2 slice 6b: estimate lines ticked for billing.
  const [toBill, setToBill] = useState<string[]>([]);

  const [rateNames, setRateNames] = useState<string[]>(['Rate 1', 'Rate 2', 'Rate 3', 'Rate 4', 'Rate 5']);
  const [cashierMayChooseRate, setCashierMayChooseRate] = useState(false);
  const isManagerOrOwner = user?.role === 'BoutiqueOwner' || user?.role === 'StoreManager' || user?.role === 'SuperAdmin';
  const canChooseRate = isManagerOrOwner || cashierMayChooseRate;
  const loadedId = useRef<string | null>(null);

  const editable = isNew || estimate?.status === 'Draft';

  const show = (e: Estimate) => {
    setEstimate(e);
    setLines(toLines(e));
    setCustomerName(e.customerName ?? '');
    setCustomerPhone(e.customerPhone ?? '');
    setNotes(e.notes ?? '');
    setDirty(false);
    setToBill([]);
  };

  useEffect(() => {
    settingsService.getEffective({ id: 'company', label: 'Company', level: 'Group', scopeId: '' })
      .then(({ data }) => {
        setCashierMayChooseRate(data.find((s) => s.key === 'billing.cashier_can_choose_rate')?.value === 'true');
        setRateNames([1, 2, 3, 4, 5].map((slot) =>
          data.find((s) => s.key === `catalog.rate_name_${slot}`)?.value?.trim() || `Rate ${slot}`));
      })
      .catch(() => {});
  }, []);

  useEffect(() => {
    if (isNew || loadedId.current === id) return;
    loadedId.current = id!;
    estimatesService.get(id!)
      .then(({ data }) => show(data))
      .catch((err) => setError(getApiError(err, 'Could not load the estimate.').message));
  }, [id, isNew]);

  const change = (fn: (prev: EditLine[]) => EditLine[]) => { setLines(fn); setDirty(true); };

  const addItem = (item: SellableProductSearchResult) => {
    change((prev) => prev.some((l) => l.productVariantId === item.productVariantId)
      ? prev.map((l) => l.productVariantId !== item.productVariantId ? l
          : l.unitId && l.unitFactor
            ? { ...l, enteredQuantity: (l.enteredQuantity ?? 1) + 1, quantity: Number((((l.enteredQuantity ?? 1) + 1) * l.unitFactor).toFixed(6)) }
            : { ...l, quantity: l.quantity + 1 })
      : [...prev, { productVariantId: item.productVariantId, productId: item.productId, productName: item.productName, sku: item.sku, quantity: 1 }]);
  };

  const setQuantity = (variantId: string, raw: string) => {
    const n = parseInt(raw, 10);
    if (isNaN(n) || n < 1) return;
    change((prev) => prev.map((l) => l.productVariantId !== variantId ? l
      : l.unitId && l.unitFactor ? { ...l, enteredQuantity: n, quantity: Number((n * l.unitFactor).toFixed(6)) } : { ...l, quantity: n }));
  };

  const setUnit = (variantId: string, unit: VariantUnit | null) => {
    change((prev) => prev.map((l) => l.productVariantId !== variantId ? l
      : unit ? { ...l, unitId: unit.unitId, unitCode: unit.code, unitFactor: unit.factor, enteredQuantity: 1, quantity: unit.factor }
             : { ...l, unitId: undefined, unitCode: undefined, unitFactor: undefined, enteredQuantity: undefined, quantity: 1 }));
  };

  const save = async () => {
    setBusy(true); setError(null); setMessage(null);
    try {
      const request = {
        expectedVersion: estimate?.version,
        shopId: shopsInUse ? currentShop?.shopId : undefined,
        customerName: customerName || undefined,
        customerPhone: customerPhone || undefined,
        notes: notes || undefined,
        lines: toInput(lines),
      };
      const { data } = isNew ? await estimatesService.create(request) : await estimatesService.update(estimate!.estimateId, request);
      show(data);
      setMessage(`Saved ${data.estimateNumber}.`);
      if (isNew) { loadedId.current = data.estimateId; navigate(`/estimates/${data.estimateId}`, { replace: true }); }
    } catch (err) {
      setError(getApiError(err, 'Could not save the estimate.').message);
    } finally {
      setBusy(false);
    }
  };

  const copy = async () => {
    if (!estimate) return;
    setBusy(true); setError(null);
    try {
      const { data } = await estimatesService.clone(estimate.estimateId);
      loadedId.current = data.estimateId;
      show(data);
      setMessage(`Copied to ${data.estimateNumber}. The original ${estimate.estimateNumber} is unchanged.`);
      navigate(`/estimates/${data.estimateId}`);
    } catch (err) {
      setError(getApiError(err, 'Could not copy the estimate.').message);
    } finally {
      setBusy(false);
    }
  };

  const cancelEstimate = async () => {
    if (!estimate || !window.confirm(`Cancel ${estimate.estimateNumber}?`)) return;
    setBusy(true); setError(null);
    try {
      const { data } = await estimatesService.cancel(estimate.estimateId, estimate.version);
      show(data);
      setMessage(`${data.estimateNumber} is cancelled.`);
    } catch (err) {
      setError(getApiError(err, 'Could not cancel the estimate.').message);
    } finally {
      setBusy(false);
    }
  };

  // W2 slice 6b (NR-09, DEC-02 default): any open lines can be billed; each line once.
  const canBill = !!estimate && !dirty && (estimate.status === 'Draft' || estimate.status === 'PartlyConverted')
    && openLines(estimate.lines).length > 0;
  const billSelected = () => {
    if (!estimate) return;
    const chosen = openLines(estimate.lines).filter((l) => toBill.includes(l.lineId));
    if (chosen.length === 0) return;
    sendToBill({ estimateId: estimate.estimateId, estimateNumber: estimate.estimateNumber, lines: chosen });
    navigate('/billing/pos');
  };

  const saved = (variantId: string) => (!dirty ? estimate?.lines.find((l) => l.productVariantId === variantId) : undefined);

  return (
    <div style={{ padding: '24px', maxWidth: '1100px' }}>
      <p><Link to="/estimates">← Estimates</Link></p>
      <h1 style={{ margin: '0 0 4px' }}>{isNew ? 'New estimate' : estimate?.estimateNumber ?? 'Estimate'}</h1>
      {estimate && (
        <p style={{ margin: '0 0 16px', color: 'var(--rs-neutral-600)' }} data-testid="estimate-status">
          {ESTIMATE_STATUS_TEXT[estimate.status]} · version {estimate.version}
          {estimate.originEstimateNumber && <> · copied from <Link to={`/estimates/${estimate.originEstimateId}`}>{estimate.originEstimateNumber}</Link></>}
        </p>
      )}
      {shopsInUse && isNew && <p style={{ fontSize: '13px' }}>Shop: <strong>{currentShop ? `${currentShop.code} – ${currentShop.name}` : 'choose a shop at the top'}</strong></p>}
      {error && <div role="alert" style={{ color: 'var(--rs-danger)', marginBottom: '12px' }}>{error}</div>}
      {message && <div role="status" style={{ color: 'var(--rs-success, #15803d)', marginBottom: '12px' }}>{message}</div>}

      <div style={{ display: 'flex', gap: '12px', flexWrap: 'wrap', marginBottom: '16px' }}>
        <label>Customer name<br /><input value={customerName} disabled={!editable} onChange={(e) => { setCustomerName(e.target.value); setDirty(true); }} /></label>
        <label>Phone<br /><input value={customerPhone} disabled={!editable} onChange={(e) => { setCustomerPhone(e.target.value); setDirty(true); }} /></label>
        <label style={{ flex: 1 }}>Notes<br /><input style={{ width: '100%' }} value={notes} disabled={!editable} onChange={(e) => { setNotes(e.target.value); setDirty(true); }} /></label>
      </div>

      {editable && <div style={{ marginBottom: '12px' }}><ProductSearchPanel onSelect={addItem} /></div>}

      <table style={{ width: '100%', borderCollapse: 'collapse' }}>
        <thead>
          <tr style={{ textAlign: 'left' }}>{canBill && <th>Bill</th>}<th>Item</th><th>Quantity</th><th>Unit</th><th>Rate</th><th style={{ textAlign: 'right' }}>Price</th><th style={{ textAlign: 'right' }}>Total</th><th /></tr>
        </thead>
        <tbody>
          {lines.map((l) => {
            const s = saved(l.productVariantId);
            return (
              <tr key={l.productVariantId} style={{ borderTop: '1px solid var(--rs-neutral-200)' }} data-testid={`estimate-line-${l.sku}`}>
                {canBill && (
                  <td>
                    {s && !s.convertedSaleId && (
                      <input type="checkbox" aria-label={`Bill ${l.sku}`} checked={toBill.includes(s.lineId)}
                        onChange={(e) => setToBill((prev) => e.target.checked ? [...prev, s.lineId] : prev.filter((x) => x !== s.lineId))} />
                    )}
                  </td>
                )}
                <td>
                  {l.productName}<br /><small>{l.sku}</small>
                  {s?.convertedSaleId && (
                    <><br /><small data-testid={`billed-${l.sku}`}>Billed: {s.convertedInvoiceNumber ?? 'yes'}</small></>
                  )}
                </td>
                <td>
                  {editable ? (
                    <input type="number" aria-label={`Quantity ${l.sku}`} min={1} style={{ width: '70px' }}
                      value={l.unitId ? l.enteredQuantity ?? 1 : l.quantity}
                      onChange={(e) => setQuantity(l.productVariantId, e.target.value)} />
                  ) : quantityLabel({ quantity: l.quantity, enteredUnitCode: l.unitCode, enteredQuantity: l.enteredQuantity })}
                </td>
                <td style={{ maxWidth: '220px' }}>
                  {editable ? (
                    <ItemUnitSelect productId={l.productId} variantId={l.productVariantId} value={l.unitId ?? ''}
                      quantity={l.enteredQuantity ?? l.quantity} noteAbout="price" onChange={(u) => setUnit(l.productVariantId, u)} />
                  ) : (l.unitCode ?? '—')}
                </td>
                <td>
                  {editable && canChooseRate ? (
                    <select aria-label={`Rate ${l.sku}`} value={l.rateSlot ?? ''}
                      onChange={(e) => change((prev) => prev.map((x) => x.productVariantId !== l.productVariantId ? x : { ...x, rateSlot: e.target.value ? Number(e.target.value) : undefined }))}>
                      <option value="">Selling price</option>
                      {rateNames.map((name, i) => <option key={i} value={i + 1}>{name}</option>)}
                    </select>
                  ) : (l.rateSlot ? rateNames[l.rateSlot - 1] : 'Selling price')}
                </td>
                <td style={{ textAlign: 'right' }}>{s ? inr(s.unitPrice) : '—'}</td>
                <td style={{ textAlign: 'right' }}>{s ? inr(s.lineTotal) : '—'}</td>
                <td>{editable && <button type="button" className="rms-button" onClick={() => change((prev) => prev.filter((x) => x.productVariantId !== l.productVariantId))}>Remove</button>}</td>
              </tr>
            );
          })}
        </tbody>
      </table>

      <p style={{ textAlign: 'right', fontWeight: 600 }} data-testid="estimate-total">
        {estimate && !dirty ? <>Total {inr(estimate.grandTotal)} (GST {inr(estimate.gstTotal)})</> : lines.length > 0 ? 'Save to see prices and total.' : ''}
      </p>

      <div style={{ display: 'flex', gap: '8px' }}>
        {editable && <button type="button" className="rms-button" disabled={busy || lines.length === 0} onClick={save}>Save estimate</button>}
        {canBill && (
          <button type="button" className="rms-button" disabled={busy || toBill.length === 0} onClick={billSelected}>
            Bill selected lines ({toBill.length})
          </button>
        )}
        {estimate && <button type="button" className="rms-button" disabled={busy || dirty} onClick={copy}>Copy</button>}
        {/* W2 slice 9: printable / PDF estimate (saved version) */}
        {estimate && (
          <button type="button" className="rms-button" disabled={dirty} title={dirty ? 'Save first' : undefined}
            onClick={() => window.open(`/estimates/${estimate.estimateId}/print`, '_blank')}>Print / PDF</button>
        )}
        {estimate && (estimate.status === 'Draft' || estimate.status === 'PartlyConverted') && (
          <button type="button" className="rms-button" disabled={busy || dirty} onClick={cancelEstimate}>Cancel estimate</button>
        )}
      </div>
    </div>
  );
}
