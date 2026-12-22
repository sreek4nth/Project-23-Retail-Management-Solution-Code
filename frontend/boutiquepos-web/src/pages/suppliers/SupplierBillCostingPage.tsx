// W3 slice 3 (NR-12, NR-17; check W3-01): costing worksheet of one supplier bill - cost parts as
// printed, the landed-cost allocation frozen at posting with the rules used, and the payable check.
import { useEffect, useState } from 'react';
import { useParams } from 'react-router-dom';
import { supplierBillService } from '../../services/supplierBills/supplierBillService';
import type { SupplierBillCosting } from '../../types/supplierBill';
import SupplierBillSettlementPanel from '../../components/suppliers/SupplierBillSettlementPanel';

const money = (n?: number | null) =>
  n == null ? '—' : `₹${n.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`;
const cell: React.CSSProperties = { padding: '8px 10px', fontSize: '13px', borderBottom: '1px solid var(--rs-neutral-300)', textAlign: 'right' };
const head: React.CSSProperties = { ...cell, fontSize: '12px', color: 'var(--rs-neutral-600)', fontWeight: 600 };

export default function SupplierBillCostingPage() {
  const { supplierBillId } = useParams<{ supplierBillId: string }>();
  const [sheet, setSheet] = useState<SupplierBillCosting | null>(null);
  const [error, setError] = useState('');

  useEffect(() => {
    if (!supplierBillId) return;
    let active = true;
    supplierBillService.getCosting(supplierBillId)
      .then(data => { if (active) setSheet(data); })
      .catch(() => { if (active) setError('The costing worksheet could not be loaded.'); });
    return () => { active = false; };
  }, [supplierBillId]);

  if (error) return <div role="alert" style={{ padding: '32px', color: 'var(--rs-danger)' }}>{error}</div>;
  if (!sheet) return <div style={{ padding: '32px', color: 'var(--rs-neutral-600)' }}>Loading…</div>;

  const parts: [string, number][] = [
    ['Lines after line discounts', sheet.subTotal],
    ['GST on the bill', sheet.taxTotal],
    ['Bill discount', sheet.billDiscountAmount === 0 ? 0 : -sheet.billDiscountAmount],   // W3-10: no "-0.00"
    ['Freight', sheet.freightAmount],
    ['Other charges', sheet.otherChargesAmount],
    ['Rounding', sheet.roundingAmount],
  ];

  return (
    <div style={{ padding: '32px', maxWidth: '1280px' }}>
      <h2 style={{ fontSize: '22px', fontWeight: 600, color: 'var(--rs-neutral-900)', margin: '0 0 4px 0' }}>
        Costing worksheet — {sheet.billNumber}
      </h2>
      <p style={{ fontSize: '14px', color: 'var(--rs-neutral-600)', margin: '0 0 16px 0' }}>
        {sheet.supplierName} · bill date {sheet.billDate} · {sheet.state}
      </p>

      <div role="note" style={{ background: 'var(--rs-warning-bg)', border: '1px solid var(--rs-warning)', borderRadius: 'var(--rs-radius)', padding: '10px 14px', fontSize: '13px', color: 'var(--rs-neutral-900)', marginBottom: '16px' }}>
        Costing rules are company settings that the accountant has not approved yet (DEC-04). The values below were frozen when the bill posted and are not changed later.
        <div style={{ marginTop: '4px' }} data-testid="costing-status"><strong>Status:</strong> {sheet.costingStatus ?? 'Not posted yet'}</div>
        {sheet.costingPolicy && <div style={{ marginTop: '2px', fontFamily: 'monospace', fontSize: '12px' }}>{sheet.costingPolicy}</div>}
      </div>

      <div style={{ display: 'flex', gap: '24px', flexWrap: 'wrap', marginBottom: '20px' }}>
        <table style={{ borderCollapse: 'collapse', minWidth: '320px' }} aria-label="Amount due">
          <tbody>
            {parts.map(([label, value]) => (
              <tr key={label}><td style={{ ...cell, textAlign: 'left' }}>{label}</td><td style={cell}>{money(value)}</td></tr>
            ))}
            <tr><td style={{ ...cell, textAlign: 'left', fontWeight: 600 }}>Amount due to supplier</td><td style={{ ...cell, fontWeight: 600 }} data-testid="grand-total">{money(sheet.grandTotal)}</td></tr>
          </tbody>
        </table>
        {sheet.isAllocated && (
          <table style={{ borderCollapse: 'collapse', minWidth: '320px' }} aria-label="Check">
            <tbody>
              <tr><td style={{ ...cell, textAlign: 'left' }}>Landed value of the lines</td><td style={cell}>{money(sheet.lines.reduce((s, l) => s + (l.landedValue ?? 0), 0))}</td></tr>
              <tr><td style={{ ...cell, textAlign: 'left' }}>GST left out of stock cost</td><td style={cell}>{money(sheet.lines.reduce((s, l) => s + l.lineTaxAmount - (l.includedTax ?? 0), 0))}</td></tr>
              <tr><td style={{ ...cell, textAlign: 'left' }}>Remainder kept separate</td><td style={cell}>{money(sheet.allocationRemainder ?? 0)}</td></tr>
              <tr><td style={{ ...cell, textAlign: 'left', fontWeight: 600 }}>Total (must equal amount due)</td><td style={{ ...cell, fontWeight: 600 }} data-testid="reconciled-total">{money(sheet.reconciledTotal)}</td></tr>
              <tr><td style={{ ...cell, textAlign: 'left' }}>Difference</td><td style={{ ...cell, color: sheet.difference ? 'var(--rs-danger)' : 'var(--rs-success)' }} data-testid="difference">{money(sheet.difference)}</td></tr>
            </tbody>
          </table>
        )}
      </div>

      <div style={{ overflowX: 'auto' }}>
        <table style={{ width: '100%', borderCollapse: 'collapse' }}>
          <thead>
            <tr>
              <th style={{ ...head, textAlign: 'left' }}>Item</th>
              {['Paid', 'Free', 'Cost', 'Value', 'Line disc.', 'GST %', 'GST', 'Bill disc. share', 'Charges share', 'GST in cost', 'Remainder', 'Landed value', 'Landed cost / unit'].map(h =>
                <th key={h} style={head}>{h}</th>)}
            </tr>
          </thead>
          <tbody>
            {sheet.lines.map(l => (
              <tr key={l.lineNumber}>
                <td style={{ ...cell, textAlign: 'left' }}>{l.productName} <span style={{ color: 'var(--rs-neutral-600)' }}>{l.sku}</span></td>
                <td style={cell}>{l.billedQuantity}</td>
                <td style={cell}>{l.freeQuantity}</td>
                <td style={cell}>{money(l.billedUnitCost)}</td>
                <td style={cell}>{money(l.lineSubTotal)}</td>
                <td style={cell}>{money(l.lineDiscountAmount)}</td>
                <td style={cell}>{l.lineTaxRatePercent}%</td>
                <td style={cell}>{money(l.lineTaxAmount)}</td>
                <td style={cell}>{money(l.allocatedBillDiscount == null ? null : -l.allocatedBillDiscount)}</td>
                <td style={cell}>{money(l.allocatedCharges)}</td>
                <td style={cell}>{money(l.includedTax)}</td>
                <td style={cell}>{money(l.allocatedRemainder)}</td>
                <td style={{ ...cell, fontWeight: 600 }}>{money(l.landedValue)}</td>
                <td style={{ ...cell, fontWeight: 600 }} data-testid={`landed-unit-${l.sku}`}>
                  {l.landedUnitCost == null ? '—' : `₹${l.landedUnitCost.toFixed(4)}`}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', marginTop: '12px' }}>
        Stock value is not changed by this worksheet: whether a bill corrects the stock cost after the goods receipt is a customer decision (DEC-04h).
      </p>
      {/* W3 slice 4: terms, cash discount and settlement of this bill. */}
      <SupplierBillSettlementPanel supplierBillId={sheet.supplierBillId} />
    </div>
  );
}
