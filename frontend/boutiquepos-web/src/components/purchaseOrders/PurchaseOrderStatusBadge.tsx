// src/components/purchaseOrders/PurchaseOrderStatusBadge.tsx
// Phase 9 — Shared status pill used across all Purchase Order screens.
// Phase 10 UI/UX: colors switched to design tokens, matching the badge set
// used everywhere else in the app (Draft/Submitted → warning-family,
// Approved → info, Cancelled → danger, Closed → success).

import type { PurchaseOrderStatus } from '../../types/purchaseOrder';

const STATUS_STYLE: Record<PurchaseOrderStatus, { bg: string; text: string }> = {
  Draft:     { bg: 'var(--rs-neutral-100)', text: 'var(--rs-neutral-600)' },
  Submitted: { bg: 'var(--rs-warning-bg)',  text: 'var(--rs-warning)' },
  Approved:  { bg: 'var(--rs-info-bg)',     text: 'var(--rs-info)' },
  Cancelled: { bg: 'var(--rs-danger-bg)',   text: 'var(--rs-danger)' },
  Closed:    { bg: 'var(--rs-success-bg)',  text: 'var(--rs-success)' },
};

export function PurchaseOrderStatusBadge({ status }: { status: PurchaseOrderStatus }) {
  const style = STATUS_STYLE[status];
  return (
    <span
      style={{
        display: 'inline-block',
        padding: '2px 10px',
        borderRadius: '999px',
        fontSize: '12px',
        fontWeight: 600,
        background: style.bg,
        color: style.text,
      }}
    >
      {status}
    </span>
  );
}