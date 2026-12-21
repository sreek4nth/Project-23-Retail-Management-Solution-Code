// W3 slice 2 (NR-11, NR-14, NR-17; check W3-01): direct purchase - goods bought and billed at once.
// One posting adds the stock once (at the chosen shop or godown) and the supplier payable once.
// Tax amounts are typed as printed on the supplier's bill; the suggested amount is only a help.
import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import VariantPicker, { variantLabel } from '../../components/catalog/VariantPicker';
import { supplierService } from '../../services/supplier/supplierService';
import { parsePlace, placeValue, stockPlacesService } from '../../services/stock/stockPlacesService';
import { directPurchaseService } from '../../services/purchasing/directPurchaseService';
import type { SupplierListItem } from '../../types/supplier';
import type { StockPlace } from '../../types/stockPlaces';
import type { DirectPurchaseLineInput, DirectPurchaseResult } from '../../types/directPurchase';

export interface DirectPurchaseRow {
  productVariantId: string;
  label: string;
  quantity: string;
  freeQuantity: string;   // W3 slice 3
  unitCost: string;
  discount: string;       // W3 slice 3: line discount ₹ as printed
  taxRate: string;
  taxAmount: string;
}

const money = (n: number) => `₹${n.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`;
const todayLocal = () => {
  const d = new Date();
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
};

// GST on (quantity x cost - line discount) at the rate, to 2 decimals - only a suggestion for the "Tax" box.
export function suggestedTax(quantity: string, unitCost: string, taxRate: string, discount = ''): string {
  const q = Number(quantity), c = Number(unitCost), r = Number(taxRate), d = Number(discount) || 0;
  if (!(q > 0) || !(c > 0) || !(r >= 0)) return '';
  return (Math.round((Math.round(q * c * 100) / 100 - d) * r) / 100).toFixed(2);
}

const twoDecimals = (n: number) => Math.round(n * 100) === n * 100;

// Checks the rows and turns them into request lines, or gives the first problem.
export function toDirectPurchaseLines(rows: DirectPurchaseRow[]): { lines: DirectPurchaseLineInput[] } | { error: string } {
  if (rows.length === 0) return { error: 'Add at least one item.' };
  const lines: DirectPurchaseLineInput[] = [];
  for (const row of rows) {
    const quantity = Number(row.quantity);
    const freeQuantity = row.freeQuantity.trim() === '' ? 0 : Number(row.freeQuantity);
    const lineDiscountAmount = row.discount.trim() === '' ? 0 : Number(row.discount);
    const unitCost = Number(row.unitCost);
    const taxRate = Number(row.taxRate);
    const taxAmount = Number(row.taxAmount);
    if (!Number.isInteger(quantity) || quantity <= 0) return { error: `Enter a whole quantity above zero for ${row.label}.` };
    if (!Number.isInteger(freeQuantity) || freeQuantity < 0) return { error: `Free quantity for ${row.label} must be a whole number, zero or more.` };
    if (!(unitCost > 0) || !twoDecimals(unitCost)) return { error: `Enter the cost per unit (before tax, 2 decimals) for ${row.label}.` };
    if (!(lineDiscountAmount >= 0) || !twoDecimals(lineDiscountAmount) || lineDiscountAmount > quantity * unitCost)
      return { error: `The discount for ${row.label} must be zero or more and not more than the line value.` };
    if (row.taxRate.trim() === '' || !(taxRate >= 0) || taxRate > 100) return { error: `Enter the GST % (0 to 100) for ${row.label}.` };
    if (row.taxAmount.trim() === '' || !(taxAmount >= 0) || Math.round(taxAmount * 100) !== taxAmount * 100)
      return { error: `Enter the tax amount printed on the bill for ${row.label} (2 decimals).` };
    lines.push({ productVariantId: row.productVariantId, quantity, freeQuantity, unitCost, lineDiscountAmount, taxRate, taxAmount });
  }
  return { lines };
}

export default function DirectPurchasePage() {
  const [suppliers, setSuppliers] = useState<SupplierListItem[]>([]);
  const [places, setPlaces] = useState<StockPlace[]>([]);
  const [supplierId, setSupplierId] = useState('');
  const [billNumber, setBillNumber] = useState('');
  const [billDate, setBillDate] = useState(todayLocal());
  const [placeChoice, setPlaceChoice] = useState('');
  const [remarks, setRemarks] = useState('');
  // W3 slice 3: bill-level cost parts as printed on the bill.
  const [billDiscount, setBillDiscount] = useState('');
  const [freight, setFreight] = useState('');
  const [otherCharges, setOtherCharges] = useState('');
  const [rounding, setRounding] = useState('');
  const [rows, setRows] = useState<DirectPurchaseRow[]>([]);
  const [error, setError] = useState('');
  const [posting, setPosting] = useState(false);
  const [result, setResult] = useState<DirectPurchaseResult | null>(null);

  useEffect(() => {
    let active = true;
    supplierService.getAll({ isActive: true })
      .then(list => { if (active) setSuppliers(list.filter(s => s.isActive)); })
      .catch(() => { if (active) setError('Suppliers could not be loaded.'); });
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

  const update = (index: number, patch: Partial<DirectPurchaseRow>) =>
    setRows(prev => prev.map((r, i) => {
      if (i !== index) return r;
      const next = { ...r, ...patch };
      // Keep suggesting the tax until the user types their own amount.
      const wasSuggested = r.taxAmount === '' || r.taxAmount === suggestedTax(r.quantity, r.unitCost, r.taxRate, r.discount);
      if (!('taxAmount' in patch) && wasSuggested) next.taxAmount = suggestedTax(next.quantity, next.unitCost, next.taxRate, next.discount);
      return next;
    }));

  const subTotal = rows.reduce((sum, r) => sum + (Number(r.quantity) || 0) * (Number(r.unitCost) || 0) - (Number(r.discount) || 0), 0);
  const taxTotal = rows.reduce((sum, r) => sum + (Number(r.taxAmount) || 0), 0);
  const parts = { billDiscountAmount: Number(billDiscount) || 0, freightAmount: Number(freight) || 0, otherChargesAmount: Number(otherCharges) || 0, roundingAmount: Number(rounding) || 0 };
  const billTotal = subTotal + taxTotal - parts.billDiscountAmount + parts.freightAmount + parts.otherChargesAmount + parts.roundingAmount;

  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError('');
    setResult(null);
    if (!supplierId) { setError('Choose the supplier.'); return; }
    if (!billNumber.trim()) { setError("Enter the supplier's bill number."); return; }
    if (!billDate || billDate > todayLocal()) { setError('The bill date cannot be in the future.'); return; }
    const checked = toDirectPurchaseLines(rows);
    if ('error' in checked) { setError(checked.error); return; }
    if ([parts.billDiscountAmount, parts.freightAmount, parts.otherChargesAmount].some(v => v < 0 || !twoDecimals(v))) {
      setError('Bill discount, freight and other charges must be zero or more (2 decimals).'); return;
    }
    if (Math.abs(parts.roundingAmount) > 1 || !twoDecimals(parts.roundingAmount)) { setError('Rounding must be between -1.00 and 1.00.'); return; }
    const place = parsePlace(placeChoice);
    setPosting(true);
    try {
      const posted = await directPurchaseService.post({
        supplierId,
        billNumber: billNumber.trim(),
        billDate,
        receivingKind: place?.kind,
        receivingLocationId: place?.locationId,
        remarks: remarks.trim() || undefined,
        ...parts,
        lines: checked.lines,
      });
      setResult(posted);
      setRows([]);
      setBillNumber('');
      setRemarks('');
      setBillDiscount(''); setFreight(''); setOtherCharges(''); setRounding('');
    } catch (err: any) {
      setError(err?.response?.data?.error ?? 'The purchase could not be posted. If the connection dropped, press Post again: it will not be posted twice.');
    } finally {
      setPosting(false);
    }
  };

  const input: React.CSSProperties = { width: '100%', padding: '8px 10px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', fontSize: '14px', boxSizing: 'border-box', background: 'var(--rs-white)', color: 'var(--rs-neutral-900)' };
  const label: React.CSSProperties = { display: 'block', fontSize: '13px', fontWeight: 500, color: 'var(--rs-neutral-900)', marginBottom: '6px' };

  return (
    <div style={{ padding: '32px', maxWidth: '1100px' }}>
      <h2 style={{ fontSize: '22px', fontWeight: 600, color: 'var(--rs-neutral-900)', margin: '0 0 4px 0' }}>Direct purchase</h2>
      <p style={{ fontSize: '14px', color: 'var(--rs-neutral-600)', margin: '0 0 20px 0' }}>
        Goods bought and billed together, without a purchase order. Posting adds the stock once and the supplier balance once.
      </p>

      {error && <div role="alert" style={{ background: 'var(--rs-danger-bg)', border: '1px solid var(--rs-danger)', borderRadius: 'var(--rs-radius)', padding: '12px 16px', color: 'var(--rs-danger)', marginBottom: '16px' }}>{error}</div>}
      {result && (
        <div role="status" style={{ background: 'var(--rs-success-bg)', border: '1px solid var(--rs-success)', borderRadius: 'var(--rs-radius)', padding: '12px 16px', color: 'var(--rs-success)', marginBottom: '16px' }}>
          Posted {result.purchaseNumber}: receipt {result.receiptNumber}{result.receivingLabel ? ` at ${result.receivingLabel}` : ''}, supplier bill {result.billNumber} ({money(result.grandTotal)}).{' '}
          <Link to={`/purchase-orders/${result.purchaseOrderId}/reconciliation`}>See quantities</Link>
          {' · '}<Link to={`/supplier-bills/${result.supplierBillId}/costing`}>See costing</Link>
          {result.costingStatus && <div style={{ fontSize: '12px', marginTop: '4px' }}>Costing: {result.costingStatus}</div>}
        </div>
      )}

      <form onSubmit={submit} style={{ background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: '24px' }}>
        <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(200px, 1fr))', gap: '16px', marginBottom: '20px' }}>
          <div>
            <label htmlFor="dp-supplier" style={label}>Supplier *</label>
            <select id="dp-supplier" value={supplierId} onChange={e => setSupplierId(e.target.value)} style={input}>
              <option value="">Choose…</option>
              {suppliers.map(s => <option key={s.supplierId} value={s.supplierId}>{s.supplierCode} – {s.name}</option>)}
            </select>
          </div>
          <div>
            <label htmlFor="dp-bill" style={label}>Supplier bill number *</label>
            <input id="dp-bill" maxLength={100} value={billNumber} onChange={e => setBillNumber(e.target.value)} style={input} />
          </div>
          <div>
            <label htmlFor="dp-date" style={label}>Bill date *</label>
            <input id="dp-date" type="date" max={todayLocal()} value={billDate} onChange={e => setBillDate(e.target.value)} style={input} />
          </div>
          {places.length > 0 && (
            <div>
              <label htmlFor="dp-place" style={label}>Receive at *</label>
              <select id="dp-place" value={placeChoice} onChange={e => setPlaceChoice(e.target.value)} style={input}>
                {places.map(p => <option key={placeValue(p)} value={placeValue(p)}>{p.label}{p.isDefault ? ' (main)' : ''}</option>)}
              </select>
            </div>
          )}
        </div>

        <p style={{ fontSize: '13px', fontWeight: 600, color: 'var(--rs-primary)', textTransform: 'uppercase', letterSpacing: '0.05em', borderBottom: '1px solid var(--rs-neutral-300)', paddingBottom: '8px', marginBottom: '12px' }}>Items</p>
        <div style={{ marginBottom: '12px', maxWidth: '520px' }}>
          <VariantPicker
            selectedLabel=""
            onSelect={v => {
              if (rows.some(r => r.productVariantId === v.productVariantId)) { setError('That item is already on the purchase.'); return; }
              setRows(prev => [...prev, { productVariantId: v.productVariantId, label: variantLabel(v), quantity: '', freeQuantity: '', unitCost: '', discount: '', taxRate: '', taxAmount: '' }]);
            }}
            onClear={() => undefined}
          />
        </div>

        {rows.length > 0 && (
          <div style={{ overflowX: 'auto', marginBottom: '16px' }}>
            <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '13px' }}>
              <thead>
                <tr>{['Item', 'Paid qty', 'Free qty', 'Cost per unit (before tax)', 'Discount ₹', 'GST %', 'Tax on bill (₹)', 'Line total', ''].map(h => (
                  <th key={h} style={{ textAlign: 'left', padding: '8px', color: 'var(--rs-neutral-600)', borderBottom: '1px solid var(--rs-neutral-300)' }}>{h}</th>))}</tr>
              </thead>
              <tbody>
                {rows.map((r, i) => {
                  const lineTotal = (Number(r.quantity) || 0) * (Number(r.unitCost) || 0) - (Number(r.discount) || 0) + (Number(r.taxAmount) || 0);
                  return (
                    <tr key={r.productVariantId}>
                      <td style={{ padding: '8px' }}>{r.label}</td>
                      <td style={{ padding: '8px', width: '90px' }}><input aria-label={`Quantity ${r.label}`} type="number" min={1} step={1} value={r.quantity} onChange={e => update(i, { quantity: e.target.value })} style={input} /></td>
                      <td style={{ padding: '8px', width: '80px' }}><input aria-label={`Free ${r.label}`} type="number" min={0} step={1} value={r.freeQuantity} onChange={e => update(i, { freeQuantity: e.target.value })} style={input} /></td>
                      <td style={{ padding: '8px', width: '140px' }}><input aria-label={`Cost ${r.label}`} type="number" min={0.01} step={0.01} value={r.unitCost} onChange={e => update(i, { unitCost: e.target.value })} style={input} /></td>
                      <td style={{ padding: '8px', width: '110px' }}><input aria-label={`Discount ${r.label}`} type="number" min={0} step={0.01} value={r.discount} onChange={e => update(i, { discount: e.target.value })} style={input} /></td>
                      <td style={{ padding: '8px', width: '90px' }}><input aria-label={`GST ${r.label}`} type="number" min={0} max={100} step={0.01} value={r.taxRate} onChange={e => update(i, { taxRate: e.target.value })} style={input} /></td>
                      <td style={{ padding: '8px', width: '130px' }}><input aria-label={`Tax ${r.label}`} type="number" min={0} step={0.01} value={r.taxAmount} onChange={e => update(i, { taxAmount: e.target.value })} style={input} /></td>
                      <td style={{ padding: '8px' }}>{money(lineTotal)}</td>
                      <td style={{ padding: '8px' }}><button type="button" className="rms-button" onClick={() => setRows(prev => prev.filter((_, j) => j !== i))}>Remove</button></td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
            <div style={{ display: 'grid', gridTemplateColumns: 'repeat(4, 1fr)', gap: '12px', marginTop: '12px' }}>
              {([['Bill discount ₹', billDiscount, setBillDiscount, 'dp-bill-discount'], ['Freight ₹', freight, setFreight, 'dp-freight'],
                 ['Other charges ₹', otherCharges, setOtherCharges, 'dp-other'], ['Rounding ₹ (±1)', rounding, setRounding, 'dp-rounding']] as const).map(([text, value, set, id]) => (
                <div key={id}>
                  <label htmlFor={id} style={label}>{text}</label>
                  <input id={id} type="number" step={0.01} value={value} onChange={e => set(e.target.value)} style={input} />
                </div>
              ))}
            </div>
            <div style={{ textAlign: 'right', marginTop: '8px', fontSize: '14px' }} data-testid="dp-totals">
              Before tax {money(subTotal)} · Tax {money(taxTotal)} · <strong>Bill total {money(billTotal)}</strong>
            </div>
          </div>
        )}

        <div style={{ marginBottom: '16px' }}>
          <label htmlFor="dp-remarks" style={label}>Remarks (optional)</label>
          <input id="dp-remarks" maxLength={500} value={remarks} onChange={e => setRemarks(e.target.value)} style={input} />
        </div>
        <div style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', marginBottom: '12px' }}>
          Type every amount as printed on the supplier's bill. The bill total is what you owe the supplier. How discounts, freight, free goods and GST go into stock cost follows the costing settings (not yet decided by the accountant, DEC-04).
        </div>
        <div style={{ display: 'flex', justifyContent: 'flex-end' }}>
          <button type="submit" disabled={posting} className="rms-button" style={{ background: 'var(--rs-primary)', color: 'var(--rs-white)', border: 'none', padding: '10px 20px' }}>
            {posting ? 'Posting…' : 'Post purchase'}
          </button>
        </div>
      </form>
    </div>
  );
}
