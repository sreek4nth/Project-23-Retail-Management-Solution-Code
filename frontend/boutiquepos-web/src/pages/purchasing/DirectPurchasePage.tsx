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

  // P3 (productization): the layout of the design package's direct purchase (three boxes: the bill, the items,
  // the bill amounts; totals and Post at the foot), rebuilt here with OUR fields and rules only. The package's extra
  // fields (received date, tax on freight, printed total, due date, cash discount) are not added: no new scope.
  const amountBoxes = ([['Bill discount ₹', billDiscount, setBillDiscount, 'dp-bill-discount'], ['Freight ₹', freight, setFreight, 'dp-freight'],
    ['Other charges ₹', otherCharges, setOtherCharges, 'dp-other'], ['Rounding ₹ (±1)', rounding, setRounding, 'dp-rounding']] as const);

  return (
    <div className="ui-page is-form rms-dp">
      <div className="ui-head">
        <div>
          <h1 className="ui-title">Direct purchase</h1>
          <p className="ui-sub">Goods bought and billed together, without a purchase order. Posting adds the stock once and the supplier balance once.</p>
        </div>
        <div className="ui-actions">
          <Link className="ui-button" to="/purchase-orders">Purchase orders</Link>
          <Link className="ui-button" to="/supplier-documents">Supplier documents</Link>
        </div>
      </div>
      <p className="ui-note is-info" data-testid="dp-po-note">
        Bill for goods you ordered on a purchase order? Do not enter it here: receive it on that purchase order and post the bill from its goods receipt, or the stock is added twice.
      </p>

      {error && <div role="alert" className="ui-note is-danger">{error}</div>}
      {result && (
        <div role="status" className="ui-note is-success">
          Posted {result.purchaseNumber}: receipt {result.receiptNumber}{result.receivingLabel ? ` at ${result.receivingLabel}` : ''}, supplier bill {result.billNumber} ({money(result.grandTotal)}).{' '}
          <Link to={`/purchase-orders/${result.purchaseOrderId}/reconciliation`}>See quantities</Link>
          {' · '}<Link to={`/supplier-bills/${result.supplierBillId}/costing`}>See costing</Link>
          {result.costingStatus && <div style={{ fontSize: '12px', marginTop: '4px' }}>Costing: {result.costingStatus}</div>}
        </div>
      )}

      <form onSubmit={submit}>
        <section className="ui-panel" aria-label="Supplier bill">
          <div className="ui-panel-head"><h2>Supplier bill</h2></div>
          <div className="ui-fields">
            <label htmlFor="dp-supplier">Supplier *
              <select id="dp-supplier" value={supplierId} onChange={e => setSupplierId(e.target.value)}>
                <option value="">Choose…</option>
                {suppliers.map(s => <option key={s.supplierId} value={s.supplierId}>{s.supplierCode} – {s.name}</option>)}
              </select>
            </label>
            <label htmlFor="dp-bill">Supplier bill number *
              <input id="dp-bill" maxLength={100} value={billNumber} onChange={e => setBillNumber(e.target.value)} />
            </label>
            <label htmlFor="dp-date">Bill date *
              <input id="dp-date" type="date" max={todayLocal()} value={billDate} onChange={e => setBillDate(e.target.value)} />
            </label>
            {places.length > 0 && (
              <label htmlFor="dp-place">Receive at *
                <select id="dp-place" value={placeChoice} onChange={e => setPlaceChoice(e.target.value)}>
                  {places.map(p => <option key={placeValue(p)} value={placeValue(p)}>{p.label}{p.isDefault ? ' (main)' : ''}</option>)}
                </select>
              </label>
            )}
            <label htmlFor="dp-remarks" className="rms-dp-wide">Remarks (optional)
              <input id="dp-remarks" maxLength={500} value={remarks} onChange={e => setRemarks(e.target.value)} />
            </label>
          </div>
        </section>

        <section className="ui-panel is-flush" aria-label="Items">
          <div className="ui-panel-head">
            <h2>Items</h2>
            <div className="rms-dp-picker">
              <VariantPicker
                selectedLabel=""
                onSelect={v => {
                  if (rows.some(r => r.productVariantId === v.productVariantId)) { setError('That item is already on the purchase.'); return; }
                  setRows(prev => [...prev, { productVariantId: v.productVariantId, label: variantLabel(v), quantity: '', freeQuantity: '', unitCost: '', discount: '', taxRate: '', taxAmount: '' }]);
                }}
                onClear={() => undefined}
              />
            </div>
          </div>
          <div className="ui-table-wrap">
            <table className="ui-table rms-dp-lines">
              <thead>
                <tr><th>#</th><th>Item</th><th className="num">Paid qty</th><th className="num">Free qty</th><th className="num">Cost per unit (before tax)</th>
                  <th className="num">Discount ₹</th><th className="num">GST %</th><th className="num">Tax on bill (₹)</th><th className="num">Line total</th><th /></tr>
              </thead>
              <tbody>
                {rows.length === 0 && (
                  <tr><td colSpan={10} className="rms-dp-empty">No items yet. Type the item's name, code, SKU or barcode above.</td></tr>
                )}
                {rows.map((r, i) => {
                  const lineTotal = (Number(r.quantity) || 0) * (Number(r.unitCost) || 0) - (Number(r.discount) || 0) + (Number(r.taxAmount) || 0);
                  return (
                    <tr key={r.productVariantId}>
                      <td>{i + 1}</td>
                      <td>{r.label}</td>
                      <td className="num"><input aria-label={`Quantity ${r.label}`} type="number" min={1} step={1} value={r.quantity} onChange={e => update(i, { quantity: e.target.value })} /></td>
                      <td className="num"><input aria-label={`Free ${r.label}`} type="number" min={0} step={1} value={r.freeQuantity} onChange={e => update(i, { freeQuantity: e.target.value })} /></td>
                      <td className="num"><input aria-label={`Cost ${r.label}`} type="number" min={0.01} step={0.01} value={r.unitCost} onChange={e => update(i, { unitCost: e.target.value })} /></td>
                      <td className="num"><input aria-label={`Discount ${r.label}`} type="number" min={0} step={0.01} value={r.discount} onChange={e => update(i, { discount: e.target.value })} /></td>
                      <td className="num"><input aria-label={`GST ${r.label}`} type="number" min={0} max={100} step={0.01} value={r.taxRate} onChange={e => update(i, { taxRate: e.target.value })} /></td>
                      <td className="num"><input aria-label={`Tax ${r.label}`} type="number" min={0} step={0.01} value={r.taxAmount} onChange={e => update(i, { taxAmount: e.target.value })} /></td>
                      <td className="num"><strong>{money(lineTotal)}</strong></td>
                      <td><button type="button" className="ui-button" onClick={() => setRows(prev => prev.filter((_, j) => j !== i))}>Remove</button></td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        </section>

        <section className="ui-panel" aria-label="Bill amounts">
          <div className="ui-panel-head"><h2>Bill amounts</h2></div>
          <div className="ui-fields">
            {amountBoxes.map(([text, value, set, id]) => (
              <label key={id} htmlFor={id}>{text}
                <input id={id} type="number" step={0.01} value={value} onChange={e => set(e.target.value)} />
              </label>
            ))}
          </div>
          <p className="ui-sub rms-dp-help">
            Type every amount as printed on the supplier's bill. The bill total is what you owe the supplier. How discounts, freight, free goods and GST go into stock cost follows the costing settings (not yet decided by the accountant, DEC-04).
          </p>
        </section>

        <div className="rms-dp-foot">
          {rows.length > 0
            ? <span data-testid="dp-totals">Before tax {money(subTotal)} · Tax {money(taxTotal)} · <strong>Bill total {money(billTotal)}</strong></span>
            : <span className="rms-muted">Add the items to see the bill total.</span>}
          <button type="submit" disabled={posting} className="ui-button is-primary">
            {posting ? 'Posting…' : 'Post purchase'}
          </button>
        </div>
      </form>
    </div>
  );
}
