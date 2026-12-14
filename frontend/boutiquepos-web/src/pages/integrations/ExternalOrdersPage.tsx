// src/pages/integrations/ExternalOrdersPage.tsx
// Phase 10 — Read-only list of orders imported from connected channels.
// Phase 10 UI/UX: colors switched to design tokens. Logic unchanged.
// Small addition: import status now rendered as a colored badge instead of
// plain text, matching the badge convention used everywhere else in the app.

import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { externalOrderService } from '../../services/integrations/externalOrderService';
import type { ExternalOrderListItem } from '../../types/integrations';

const STATUS_STYLE: Record<string, { bg: string; color: string }> = {
  Imported: { bg: 'var(--rs-success-bg)', color: 'var(--rs-success)' },
  Pending:  { bg: 'var(--rs-warning-bg)', color: 'var(--rs-warning)' },
  Failed:   { bg: 'var(--rs-danger-bg)',  color: 'var(--rs-danger)' },
};

export default function ExternalOrdersPage() {
  const [orders, setOrders] = useState<ExternalOrderListItem[]>([]);
  const [loading, setLoading] = useState(true);

  useEffect(() => {
    (async () => {
      const data = await externalOrderService.getAll();
      setOrders(data);
      setLoading(false);
    })();
  }, []);

  return (
    <div style={{ padding: '24px' }}>
      <h1 style={{ fontSize: '22px', fontWeight: 600, marginBottom: '4px', color: 'var(--rs-neutral-900)' }}>Imported Orders</h1>
      <p style={{ color: 'var(--rs-neutral-600)', marginBottom: '16px' }}>
        Orders imported from connected channels, for visibility only — these do not appear in POS Billing or Sales Reports.
      </p>

      {loading && <p style={{ color: 'var(--rs-neutral-600)' }}>Loading...</p>}

      {!loading && orders.length === 0 && <p style={{ color: 'var(--rs-neutral-600)' }}>No orders imported yet.</p>}

      {orders.length > 0 && (
        <table style={{ width: '100%', borderCollapse: 'collapse' }}>
          <thead>
            <tr style={{ textAlign: 'left', borderBottom: '1px solid var(--rs-neutral-300)', background: 'var(--rs-neutral-100)' }}>
              <th style={{ padding: '10px 12px', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-600)' }}>Order #</th>
              <th style={{ padding: '10px 12px', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-600)' }}>Channel</th>
              <th style={{ padding: '10px 12px', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-600)' }}>Date</th>
              <th style={{ padding: '10px 12px', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-600)' }}>Customer</th>
              <th style={{ padding: '10px 12px', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-600)' }}>Total</th>
              <th style={{ padding: '10px 12px', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-600)' }}>Status</th>
              <th style={{ padding: '10px 12px' }}></th>
            </tr>
          </thead>
          <tbody>
            {orders.map((o) => {
              const style = STATUS_STYLE[o.importStatus] ?? { bg: 'var(--rs-neutral-100)', color: 'var(--rs-neutral-600)' };
              return (
                <tr key={o.externalOrderId} style={{ borderBottom: '1px solid var(--rs-neutral-300)' }}>
                  <td style={{ padding: '10px 12px', fontSize: '13px', color: 'var(--rs-neutral-900)', fontFamily: 'monospace' }}>{o.externalOrderNumber}</td>
                  <td style={{ padding: '10px 12px', fontSize: '13px', color: 'var(--rs-neutral-900)' }}>{o.providerDisplayName}</td>
                  <td style={{ padding: '10px 12px', fontSize: '13px', color: 'var(--rs-neutral-600)' }}>{new Date(o.orderedAt).toLocaleDateString()}</td>
                  <td style={{ padding: '10px 12px', fontSize: '13px', color: 'var(--rs-neutral-900)' }}>{o.customerName || '—'}</td>
                  <td style={{ padding: '10px 12px', fontSize: '13px', fontWeight: 500, color: 'var(--rs-neutral-900)' }}>{o.currency} {o.totalAmount.toFixed(2)}</td>
                  <td style={{ padding: '10px 12px' }}>
                    <span style={{ fontSize: '12px', fontWeight: 500, padding: '2px 10px', borderRadius: '12px', background: style.bg, color: style.color }}>
                      {o.importStatus}
                    </span>
                  </td>
                  <td style={{ padding: '10px 12px' }}>
                    <Link to={`/integrations/orders/${o.externalOrderId}`} style={{ color: 'var(--rs-primary)', fontSize: '13px' }}>
                      View
                    </Link>
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
      )}
    </div>
  );
}