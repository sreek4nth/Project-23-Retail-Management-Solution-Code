import type { DiscountType } from '../../types/billing';
import { requiresManagerApproval } from '../../services/billing/discountThreshold';

interface DiscountControlsProps {
  invoiceDiscountType?: DiscountType;
  invoiceDiscountValue?: number;
  subtotal: number;
  onChange: (type?: DiscountType, value?: number) => void;
  /** P5d: the counter calls it "Bill discount"; the POS page keeps "Invoice Discount". */
  label?: string;
}

export default function DiscountControls({
  invoiceDiscountType,
  invoiceDiscountValue,
  subtotal,
  onChange,
  label = 'Invoice Discount',
}: DiscountControlsProps) {
  const overLimit = requiresManagerApproval(invoiceDiscountType, invoiceDiscountValue, subtotal);
  return (
    <div style={{ borderTop: '1px solid var(--rs-neutral-300)', paddingTop: '12px', marginTop: '12px' }}>
      <h4 style={{ fontSize: '14px', fontWeight: 600, margin: '0 0 8px 0', color: 'var(--rs-neutral-900)' }}>
        {label}
      </h4>
      <div style={{ display: 'flex', alignItems: 'center', gap: '8px' }}>
        <select
          value={invoiceDiscountType ?? ''}
          onChange={(e) => onChange((e.target.value || undefined) as DiscountType | undefined, invoiceDiscountValue)}
          style={{ fontSize: '13px', padding: '4px 6px', borderRadius: 'var(--rs-radius)', border: '1px solid var(--rs-neutral-300)' }}
        >
          <option value="">None</option>
          <option value="Percentage">%</option>
          <option value="Fixed">₹ Fixed</option>
        </select>
        <input
          type="number"
          min={0}
          disabled={!invoiceDiscountType}
          value={invoiceDiscountValue ?? ''}
          onChange={(e) => onChange(invoiceDiscountType, Number(e.target.value) || undefined)}
          style={{ width: '80px', fontSize: '13px', padding: '4px 6px', borderRadius: 'var(--rs-radius)', border: '1px solid var(--rs-neutral-300)' }}
        />
      </div>
      {overLimit && (
        <p style={{ fontSize: '12px', color: 'var(--rs-danger)', margin: '6px 0 0 0' }}>
          Discounts over 10% require manager approval.
        </p>
      )}
    </div>
  );
}
