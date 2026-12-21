// src/pages/suppliers/PostSupplierBillPage.tsx
// C4 Step 2 — supplier bill posting UI (gap-table item: "Supplier bill
// posting — no UI"). Reached from a Goods Receipt detail page, since billing
// is naturally matched against what was actually received (ADR 003).
//
// Flow:
//  1. Load the GRN (for its lines) and its parent PO (for the supplier).
//  2. Pre-fill each bill line from the GRN line: billed = received by
//     default, so the common no-discrepancy path needs no changes.
//  3. POST /api/supplier-bills. If every line matches, the bill posts
//     immediately. If a line's billed qty/cost differs from the matched
//     GRN line, that line comes back DiscrepancyPendingApproval and the bill
//     is Disputed — resolved inline via the existing PIN-based
//     issue-discrepancy-token / approve-discrepancy endpoints
//     (ApprovalPurpose.BillDiscrepancy), one line at a time.

import { useEffect, useState, type FormEvent } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { goodsReceiptService } from '../../services/purchaseOrders/goodsReceiptService';
import { purchaseOrderService } from '../../services/purchaseOrders/purchaseOrderService';
import { supplierBillService } from '../../services/supplierBills/supplierBillService';
import ResolveDiscrepancyDialog from '../../components/suppliers/ResolveDiscrepancyDialog';
import type { SupplierBillFormLine } from '../../types/supplierBill';
import type {
  PostSupplierBillResult,
  PostSupplierBillLineResult,
} from '../../types/supplierBill';

const today = () => new Date().toISOString().slice(0, 10);

const inputStyle: React.CSSProperties = {
  width: '100%',
  padding: '6px 8px',
  borderRadius: 'var(--rs-radius)',
  border: '1px solid var(--rs-neutral-300)',
  fontSize: '13px',
  color: 'var(--rs-neutral-900)',
  background: 'var(--rs-white)',
  boxSizing: 'border-box',
};

// ─── Main page ────────────────────────────────────────────────────────────────

export default function PostSupplierBillPage() {
  const { goodsReceiptId } = useParams<{ goodsReceiptId: string }>();
  const navigate = useNavigate();

  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);

  const [supplierId, setSupplierId] = useState('');
  const [supplierName, setSupplierName] = useState('');
  const [poNumber, setPoNumber] = useState('');
  const [purchaseOrderId, setPurchaseOrderId] = useState('');

  const [billNumber, setBillNumber] = useState('');
  const [billDate, setBillDate] = useState(today());
  const [remarks, setRemarks] = useState('');
  const [lines, setLines] = useState<SupplierBillFormLine[]>([]);
  // W3 slice 3: bill-level cost parts as printed on the bill.
  const [billDiscount, setBillDiscount] = useState('0');
  const [freight, setFreight] = useState('0');
  const [otherCharges, setOtherCharges] = useState('0');
  const [rounding, setRounding] = useState('0');

  const [submitting, setSubmitting] = useState(false);
  const [submitError, setSubmitError] = useState<string | null>(null);
  const [result, setResult] = useState<PostSupplierBillResult | null>(null);
  const [resolvingLine, setResolvingLine] = useState<PostSupplierBillLineResult | null>(null);

  useEffect(() => {
    if (!goodsReceiptId) return;
    (async () => {
      setLoading(true);
      setLoadError(null);
      try {
        const gr = await goodsReceiptService.getById(goodsReceiptId);
        const po = await purchaseOrderService.getById(gr.purchaseOrderId);
        setSupplierId(po.supplierId);
        setSupplierName(po.supplierName);
        setPoNumber(gr.poNumber);
        setPurchaseOrderId(gr.purchaseOrderId);
        setLines(
          gr.lineItems.map((li, i) => ({
            lineNumber: i + 1,
            sku: li.sku,
            productVariantId: li.productVariantId,
            goodsReceiptLineItemId: li.goodsReceiptLineItemId,
            receivedQuantity: li.receivedQuantity,
            actualCostPrice: li.actualCostPrice,
            billedQuantity: String(li.receivedQuantity),
            billedUnitCost: String(li.actualCostPrice),
            lineTaxRatePercent: '0',
            receivedFreeQuantity: li.freeQuantity ?? 0,
            freeQuantity: String(li.freeQuantity ?? 0),
            lineDiscount: '0',
          }))
        );
      } catch {
        setLoadError('Could not load the goods receipt or its purchase order.');
      } finally {
        setLoading(false);
      }
    })();
  }, [goodsReceiptId]);

  const updateLine = (index: number, patch: Partial<SupplierBillFormLine>) => {
    setLines((prev) => prev.map((l, i) => (i === index ? { ...l, ...patch } : l)));
  };

  const lineTotals = (l: SupplierBillFormLine) => {
    const qty = Number(l.billedQuantity) || 0;
    const cost = Number(l.billedUnitCost) || 0;
    const rate = (Number(l.lineTaxRatePercent) || 0) / 100;
    const subTotal = Math.round(qty * cost * 100) / 100;
    // W3 slice 3: tax on the value after the line discount.
    const discount = Number(l.lineDiscount) || 0;
    const taxAmount = Math.round((subTotal - discount) * rate * 100) / 100;
    return { subTotal, taxAmount, lineTotal: subTotal - discount + taxAmount };
  };

  // W3 slice 3: lines - bill discount + freight + other charges + rounding.
  const grandTotal = lines.reduce((sum, l) => sum + lineTotals(l).lineTotal, 0)
    - (Number(billDiscount) || 0) + (Number(freight) || 0) + (Number(otherCharges) || 0) + (Number(rounding) || 0);

  const handleSubmit = async (e: FormEvent) => {
    e.preventDefault();
    setSubmitError(null);

    if (!billNumber.trim()) {
      setSubmitError('Enter a bill number.');
      return;
    }
    for (const l of lines) {
      const qty = Number(l.billedQuantity);
      const cost = Number(l.billedUnitCost);
      if (!Number.isFinite(qty) || qty <= 0) {
        setSubmitError(`Line for ${l.sku}: billed quantity must be greater than zero.`);
        return;
      }
      if (!Number.isFinite(cost) || cost < 0) {
        setSubmitError(`Line for ${l.sku}: billed unit cost must be zero or greater.`);
        return;
      }
      if (!(Number(l.freeQuantity) >= 0) || !(Number(l.lineDiscount) >= 0)) {
        setSubmitError(`Line for ${l.sku}: free quantity and discount must be zero or more.`);
        return;
      }
    }
    for (const [label, value] of [['Bill discount', billDiscount], ['Freight', freight], ['Other charges', otherCharges]] as const) {
      if (!(Number(value) >= 0)) { setSubmitError(`${label} must be zero or more.`); return; }
    }
    if (!(Math.abs(Number(rounding) || 0) <= 1)) { setSubmitError('Rounding must be between -1.00 and 1.00.'); return; }

    setSubmitting(true);
    try {
      const res = await supplierBillService.postBill({
        supplierId,
        purchaseOrderId,
        billNumber: billNumber.trim(),
        billDate,
        remarks: remarks.trim() || undefined,
        billDiscountAmount: Number(billDiscount) || 0,
        freightAmount: Number(freight) || 0,
        otherChargesAmount: Number(otherCharges) || 0,
        roundingAmount: Number(rounding) || 0,
        lines: lines.map((l) => {
          const { taxAmount } = lineTotals(l);
          return {
            lineNumber: l.lineNumber,
            productVariantId: l.productVariantId,
            billedQuantity: Number(l.billedQuantity),
            billedUnitCost: Number(l.billedUnitCost),
            lineTaxRate: (Number(l.lineTaxRatePercent) || 0) / 100,
            lineTaxAmount: taxAmount,
            matchedGoodsReceiptLineItemId: l.goodsReceiptLineItemId,
            freeQuantity: Number(l.freeQuantity) || 0,
            lineDiscountAmount: Number(l.lineDiscount) || 0,
          };
        }),
      });
      setResult(res);
    } catch (err: any) {
      setSubmitError(err?.response?.data?.error ?? 'Could not post the supplier bill.');
    } finally {
      setSubmitting(false);
    }
  };

  const currency = (n: number) => `₹${n.toLocaleString('en-IN', { minimumFractionDigits: 2 })}`;

  if (loading) return <div style={{ padding: '32px', color: 'var(--rs-neutral-600)' }}>Loading…</div>;
  if (loadError) return <div style={{ padding: '32px', color: 'var(--rs-danger)' }}>{loadError}</div>;

  return (
    <div style={{ padding: '32px', maxWidth: '900px' }}>
      <button
        onClick={() => navigate(`/goods-receipts/${goodsReceiptId}`)}
        style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', background: 'none', border: 'none', cursor: 'pointer', padding: 0, marginBottom: '16px' }}
      >
        ← Back to goods receipt
      </button>

      <h2 style={{ fontSize: '22px', fontWeight: '600', color: 'var(--rs-neutral-900)', margin: '0 0 4px 0' }}>
        Post Supplier Bill
      </h2>
      <p style={{ fontSize: '14px', color: 'var(--rs-neutral-600)', margin: '0 0 24px 0' }}>
        {supplierName} · Against {poNumber}
      </p>

      {!result ? (
        <form onSubmit={handleSubmit}>
          <div style={{ background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: '20px 24px', marginBottom: '20px' }}>
            <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '16px', marginBottom: '16px' }}>
              <div>
                <label style={{ display: 'block', fontSize: '13px', fontWeight: 500, color: 'var(--rs-neutral-900)', marginBottom: '4px' }}>Bill number</label>
                <input type="text" value={billNumber} onChange={(e) => setBillNumber(e.target.value)} required data-testid="bill-number-input" style={inputStyle} />
              </div>
              <div>
                <label style={{ display: 'block', fontSize: '13px', fontWeight: 500, color: 'var(--rs-neutral-900)', marginBottom: '4px' }}>Bill date</label>
                <input type="date" value={billDate} onChange={(e) => setBillDate(e.target.value)} required data-testid="bill-date-input" style={inputStyle} />
              </div>
            </div>
            <div>
              <label style={{ display: 'block', fontSize: '13px', fontWeight: 500, color: 'var(--rs-neutral-900)', marginBottom: '4px' }}>Remarks (optional)</label>
              <input type="text" value={remarks} onChange={(e) => setRemarks(e.target.value)} style={inputStyle} />
            </div>
          </div>

          <div style={{ background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', overflowX: 'auto', marginBottom: '20px' }}>
            <table style={{ width: '100%', borderCollapse: 'collapse' }}>
              <thead>
                <tr style={{ background: 'var(--rs-neutral-100)' }}>
                  {['SKU', 'Received', 'Billed Qty', 'Free', 'GRN Cost', 'Billed Cost', 'Discount ₹', 'Tax %', 'Line Total'].map((h) => (
                    <th key={h} style={{ padding: '10px 12px', textAlign: 'left', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-600)', textTransform: 'uppercase', borderBottom: '1px solid var(--rs-neutral-300)' }}>{h}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {lines.map((l, i) => {
                  const { lineTotal } = lineTotals(l);
                  const mismatched =
                    Number(l.billedQuantity) !== l.receivedQuantity ||
                    Number(l.billedUnitCost) !== l.actualCostPrice ||
                    Number(l.freeQuantity) !== l.receivedFreeQuantity;
                  return (
                    <tr key={l.goodsReceiptLineItemId} style={{ borderBottom: '1px solid var(--rs-neutral-300)', background: mismatched ? 'var(--rs-warning-bg)' : undefined }}>
                      <td style={{ padding: '8px 12px', fontSize: '13px', fontFamily: 'monospace', color: 'var(--rs-neutral-900)' }}>{l.sku}</td>
                      <td style={{ padding: '8px 12px', fontSize: '13px', color: 'var(--rs-neutral-600)' }}>
                        {l.receivedQuantity}{l.receivedFreeQuantity > 0 ? ` + ${l.receivedFreeQuantity} free` : ''}
                      </td>
                      <td style={{ padding: '8px 12px', width: '100px' }}>
                        <input type="number" step="0.01" min="0" value={l.billedQuantity} onChange={(e) => updateLine(i, { billedQuantity: e.target.value })} style={inputStyle} data-testid={`billed-qty-${i}`} />
                      </td>
                      <td style={{ padding: '8px 12px', width: '80px' }}>
                        <input type="number" step="1" min="0" value={l.freeQuantity} onChange={(e) => updateLine(i, { freeQuantity: e.target.value })} style={inputStyle} data-testid={`free-qty-${i}`} aria-label={`Free ${l.sku}`} />
                      </td>
                      <td style={{ padding: '8px 12px', fontSize: '13px', color: 'var(--rs-neutral-600)' }}>{currency(l.actualCostPrice)}</td>
                      <td style={{ padding: '8px 12px', width: '110px' }}>
                        <input type="number" step="0.01" min="0" value={l.billedUnitCost} onChange={(e) => updateLine(i, { billedUnitCost: e.target.value })} style={inputStyle} data-testid={`billed-cost-${i}`} />
                      </td>
                      <td style={{ padding: '8px 12px', width: '100px' }}>
                        <input type="number" step="0.01" min="0" value={l.lineDiscount} onChange={(e) => updateLine(i, { lineDiscount: e.target.value })} style={inputStyle} data-testid={`line-discount-${i}`} aria-label={`Discount ${l.sku}`} />
                      </td>
                      <td style={{ padding: '8px 12px', width: '80px' }}>
                        <input type="number" step="0.01" min="0" value={l.lineTaxRatePercent} onChange={(e) => updateLine(i, { lineTaxRatePercent: e.target.value })} style={inputStyle} data-testid={`tax-rate-${i}`} />
                      </td>
                      <td style={{ padding: '8px 12px', fontSize: '13px', fontWeight: 500, color: 'var(--rs-neutral-900)' }}>{currency(lineTotal)}</td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>

          {/* W3 slice 3: bill-level cost parts, kept separately on the bill. */}
          <div style={{ display: 'grid', gridTemplateColumns: 'repeat(4, 1fr)', gap: '12px', marginBottom: '16px' }}>
            {([['Bill discount ₹', billDiscount, setBillDiscount, 'bill-discount'], ['Freight ₹', freight, setFreight, 'freight'],
               ['Other charges ₹', otherCharges, setOtherCharges, 'other-charges'], ['Rounding ₹ (±1)', rounding, setRounding, 'rounding']] as const).map(([label, value, set, id]) => (
              <div key={id}>
                <label htmlFor={id} style={{ display: 'block', fontSize: '13px', fontWeight: 500, color: 'var(--rs-neutral-900)', marginBottom: '4px' }}>{label}</label>
                <input id={id} type="number" step="0.01" value={value} onChange={(e) => set(e.target.value)} style={inputStyle} />
              </div>
            ))}
          </div>

          <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', margin: '0 0 16px 0' }}>
            Highlighted rows differ from the matched goods receipt quantity/cost and will require
            manager approval before the bill can post.
          </p>

          {submitError && (
            <div style={{ background: 'var(--rs-danger-bg)', border: '1px solid var(--rs-danger)', borderRadius: 'var(--rs-radius)', padding: '12px 16px', color: 'var(--rs-danger)', fontSize: '13px', marginBottom: '16px' }}>
              {submitError}
            </div>
          )}

          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
            <span style={{ fontSize: '16px', fontWeight: 700, color: 'var(--rs-neutral-900)' }}>
              Grand Total: {currency(grandTotal)}
            </span>
            <button
              type="submit"
              disabled={submitting}
              data-testid="post-supplier-bill-submit"
              style={{ padding: '10px 20px', border: 'none', borderRadius: 'var(--rs-radius)', background: 'var(--rs-primary)', color: 'var(--rs-white)', fontSize: '14px', fontWeight: 600, cursor: submitting ? 'not-allowed' : 'pointer', opacity: submitting ? 0.6 : 1 }}
            >
              {submitting ? 'Posting...' : 'Post Bill'}
            </button>
          </div>
        </form>
      ) : (
        <div style={{ background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: '24px' }}>
          <div style={{ display: 'flex', alignItems: 'center', gap: '10px', marginBottom: '16px' }}>
            <h3 style={{ fontSize: '18px', fontWeight: 600, color: 'var(--rs-neutral-900)', margin: 0 }}>
              {result.billNumber}
            </h3>
            <span style={{
              padding: '2px 10px', borderRadius: '999px', fontSize: '12px', fontWeight: 600,
              background: result.state === 'Posted' ? 'var(--rs-success-bg)' : 'var(--rs-warning-bg)',
              color: result.state === 'Posted' ? 'var(--rs-success)' : 'var(--rs-warning)',
            }}>
              {result.state}
            </span>
          </div>

          <p style={{ fontSize: '14px', color: 'var(--rs-neutral-600)', margin: '0 0 16px 0' }}>
            Grand total {currency(result.grandTotal)}.{' '}
            {result.state === 'Disputed'
              ? 'One or more lines need manager approval before this bill posts.'
              : 'All lines matched and the bill has posted.'}
          </p>
          {result.costingStatus && (
            <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: '0 0 16px 0' }}>
              Costing: {result.costingStatus}{' '}
              <Link to={`/supplier-bills/${result.supplierBillId}/costing`}>See costing worksheet</Link>
            </p>
          )}

          <table style={{ width: '100%', borderCollapse: 'collapse', marginBottom: '16px' }}>
            <thead>
              <tr style={{ background: 'var(--rs-neutral-100)' }}>
                {['Line', 'Match State', 'Variance Qty', 'Variance Cost', ''].map((h) => (
                  <th key={h} style={{ padding: '8px 12px', textAlign: 'left', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-600)', textTransform: 'uppercase', borderBottom: '1px solid var(--rs-neutral-300)' }}>{h}</th>
                ))}
              </tr>
            </thead>
            <tbody>
              {result.lines.map((lr) => (
                <tr key={lr.supplierBillLineItemId} style={{ borderBottom: '1px solid var(--rs-neutral-300)' }}>
                  <td style={{ padding: '8px 12px', fontSize: '13px' }}>{lr.lineNumber}</td>
                  <td style={{ padding: '8px 12px', fontSize: '13px' }}>{lr.matchState}</td>
                  <td style={{ padding: '8px 12px', fontSize: '13px' }}>{lr.varianceQuantity ?? '—'}</td>
                  <td style={{ padding: '8px 12px', fontSize: '13px' }}>{lr.varianceUnitCost != null ? currency(lr.varianceUnitCost) : '—'}</td>
                  <td style={{ padding: '8px 12px' }}>
                    {lr.matchState === 'DiscrepancyPendingApproval' && (
                      <button
                        onClick={() => setResolvingLine(lr)}
                        data-testid={`resolve-line-${lr.lineNumber}`}
                        style={{ padding: '4px 10px', fontSize: '12px', border: '1px solid var(--rs-primary)', borderRadius: 'var(--rs-radius)', background: 'var(--rs-white)', color: 'var(--rs-primary)', cursor: 'pointer' }}
                      >
                        Resolve
                      </button>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>

          <button
            onClick={() => navigate(`/purchase-orders/${purchaseOrderId}`)}
            style={{ padding: '8px 16px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', background: 'var(--rs-white)', fontSize: '13px', cursor: 'pointer', color: 'var(--rs-neutral-900)' }}
          >
            Back to purchase order
          </button>
        </div>
      )}

      {resolvingLine && (
        <ResolveDiscrepancyDialog
          supplierBillLineItemId={resolvingLine.supplierBillLineItemId}
          onResolved={(approveResult) => {
            setResolvingLine(null);
            setResult((prev) =>
              prev
                ? {
                    ...prev,
                    state: approveResult.state as PostSupplierBillResult['state'],
                    lines: prev.lines.map((l) =>
                      l.supplierBillLineItemId === resolvingLine.supplierBillLineItemId
                        ? { ...l, matchState: 'DiscrepancyApproved' }
                        : l
                    ),
                  }
                : prev
            );
          }}
          onCancel={() => setResolvingLine(null)}
        />
      )}
    </div>
  );
}
