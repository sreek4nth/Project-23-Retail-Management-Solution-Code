import type { CartItem, DiscountType } from '../../types/billing';
import { calculateSale } from '../../services/billing/saleCalculator';
import { effectiveUnitPrice } from '../../services/billing/priceOverride';

interface GstSummaryPanelProps {
  items: CartItem[];
  invoiceDiscountType?: DiscountType;
  invoiceDiscountValue?: number;
}

export default function GstSummaryPanel({ items, invoiceDiscountType, invoiceDiscountValue }: GstSummaryPanelProps) {
  const calc = calculateSale(
    items.map((i) => ({
      productVariantId: i.productVariantId,
      quantity: i.quantity,
      unitPrice: effectiveUnitPrice(i),
           gstRate: i.gstRate,
      taxInclusive: i.isTaxInclusive, // W2 slice 1 (GAP-W0-005): same basis as checkout and the posted invoice
      lineDiscountType: i.lineDiscountType,
      lineDiscountValue: i.lineDiscountValue,
    })),
    invoiceDiscountType,
    invoiceDiscountValue
  );

  return (
    <div style={{ borderTop: '1px solid var(--rs-neutral-300)', paddingTop: '12px', marginTop: '12px' }}>
      <h4 style={{ fontSize: '14px', fontWeight: 600, margin: '0 0 8px 0', color: 'var(--rs-neutral-900)' }}>
        Bill Summary
      </h4>
      <div style={{ fontSize: '13px', display: 'flex', flexDirection: 'column', gap: '4px' }}>
        <Row label="Subtotal" value={calc.subTotal} />
        <Row label="Item Discounts" value={-calc.itemDiscountTotal} negative />
        <Row label="Invoice Discount" value={-calc.invoiceDiscountAmount} negative />
        <Row label="Taxable Total" value={calc.taxableTotal} />
        <Row label="GST" value={calc.gstTotal} />
        <Row label="Grand Total" value={calc.grandTotal} bold large />
      </div>
      {/* Info-style note — matches the Alert "info" tone from the design system */}
      <p
        style={{
          fontSize: '11px',
          color: 'var(--rs-info)',
          background: 'var(--rs-info-bg)',
          padding: '8px 10px',
          borderRadius: 'var(--rs-radius)',
          margin: '8px 0 0 0',
        }}
      >
        Estimate only — payment and invoice number are not yet included. Server recalculates authoritatively at
        checkout.
      </p>
    </div>
  );
}

function Row({
  label,
  value,
  negative,
  bold,
  large,
}: {
  label: string;
  value: number;
  negative?: boolean;
  bold?: boolean;
  large?: boolean;
}) {
  return (
    <div
      style={{
        display: 'flex',
        justifyContent: 'space-between',
        fontWeight: bold ? 600 : 400,
        fontSize: large ? '16px' : '13px',
        color: 'var(--rs-neutral-900)',
      }}
    >
      <span>{label}</span>
      <span style={{ color: negative && value !== 0 ? 'var(--rs-success)' : undefined }}>
        {negative ? '−' : ''}₹{Math.abs(value).toFixed(2)}
      </span>
    </div>
  );
}