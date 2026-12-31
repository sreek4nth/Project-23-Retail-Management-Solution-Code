// src/pages/integrations/ExternalOrderDetailPage.tsx
// Phase 10 — Detail view of a single imported external order.
// Phase 10 UI/UX: colors switched to design tokens. Added a "back" link,
// matching the same fix already applied to the Sync & Errors page — this
// page had the identical missing-navigation gap. Logic unchanged.

import { useEffect, useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { externalOrderService } from '../../services/integrations/externalOrderService';
import type { ExternalOrderDetail } from '../../types/integrations';

export default function ExternalOrderDetailPage() {
  const { externalOrderId } = useParams();
  const [order, setOrder] = useState<ExternalOrderDetail | null>(null);

  useEffect(() => {
    if (externalOrderId) {
      externalOrderService.getById(externalOrderId).then(setOrder);
    }
  }, [externalOrderId]);

  if (!order) return <div style={{ padding: '24px', color: 'var(--rs-neutral-600)' }}>Loading...</div>;

  return (
    <div className="ui-page rms-legacy" style={{ maxWidth: '720px' }}>
      {/* NEW — back link */}
      <Link
        to="/integrations/orders"
        style={{ fontSize: '13px', color: 'var(--rs-primary)', textDecoration: 'none', display: 'inline-block', marginBottom: '12px' }}
      >
        ← Back to imported orders
      </Link>

      <h1 className="ui-title">
        Order {order.externalOrderNumber}
      </h1>
      <p className="ui-sub">
        {order.providerDisplayName} · {new Date(order.orderedAt).toLocaleString()}
      </p>

      <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '10px', marginBottom: '20px', fontSize: '14px', background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: '16px 20px' }}>
        <div><span style={{ color: 'var(--rs-neutral-600)' }}>Customer:</span> <span style={{ color: 'var(--rs-neutral-900)', fontWeight: 500 }}>{order.customerName || '—'}</span></div>
        <div><span style={{ color: 'var(--rs-neutral-600)' }}>Phone:</span> <span style={{ color: 'var(--rs-neutral-900)', fontWeight: 500 }}>{order.customerPhone || '—'}</span></div>
        <div><span style={{ color: 'var(--rs-neutral-600)' }}>Total:</span> <span style={{ color: 'var(--rs-neutral-900)', fontWeight: 500 }}>{order.currency} {order.totalAmount.toFixed(2)}</span></div>
        <div><span style={{ color: 'var(--rs-neutral-600)' }}>Payment Reference:</span> <span style={{ color: 'var(--rs-neutral-900)', fontWeight: 500 }}>{order.paymentReference || '—'}</span></div>
        <div><span style={{ color: 'var(--rs-neutral-600)' }}>Status:</span> <span style={{ color: 'var(--rs-neutral-900)', fontWeight: 500 }}>{order.importStatus}</span></div>
      </div>

      <h3 style={{ fontSize: '15px', fontWeight: 600, marginBottom: '8px', color: 'var(--rs-neutral-900)' }}>Line Items</h3>
      <table className="ui-table">
        <thead>
          <tr style={{ textAlign: 'left', borderBottom: '1px solid var(--rs-neutral-300)', background: 'var(--rs-neutral-100)' }}>
            <th>External SKU/Variant</th>
            <th>Mapped?</th>
            <th>Qty</th>
            <th>Unit Price</th>
            <th>Line Total</th>
          </tr>
        </thead>
        <tbody>
          {order.items.map((item, idx) => (
            <tr key={idx}>
              <td style={{ fontFamily: 'monospace' }}>{item.externalVariantId}</td>
              <td>
                {item.isMapped ? (
                  <span style={{ fontSize: '12px', fontWeight: 500, padding: '2px 10px', borderRadius: '12px', background: 'var(--rs-success-bg)', color: 'var(--rs-success)' }}>Mapped</span>
                ) : (
                  <span style={{ fontSize: '12px', fontWeight: 500, padding: '2px 10px', borderRadius: '12px', background: 'var(--rs-danger-bg)', color: 'var(--rs-danger)' }}>Unmapped</span>
                )}
              </td>
              <td>{item.quantity}</td>
              <td>{item.unitPrice.toFixed(2)}</td>
              <td style={{ fontWeight: 500 }}>{item.lineTotal.toFixed(2)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}