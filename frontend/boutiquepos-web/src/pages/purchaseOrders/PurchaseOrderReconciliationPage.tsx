// src/pages/purchaseOrders/PurchaseOrderReconciliationPage.tsx
// Phase 9 — Ordered vs received quantities and cost variance report.
// Phase 10 UI/UX: colors switched to design tokens. Logic unchanged.

import { useEffect, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { purchaseOrderService } from '../../services/purchaseOrders/purchaseOrderService';
import { PurchaseOrderStatusBadge } from '../../components/purchaseOrders/PurchaseOrderStatusBadge';
import type { PurchaseOrderReconciliation } from '../../types/purchaseOrder';

export default function PurchaseOrderReconciliationPage() {
  const { purchaseOrderId } = useParams<{ purchaseOrderId: string }>();
  const navigate = useNavigate();

  const [data, setData]       = useState<PurchaseOrderReconciliation | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError]     = useState<string | null>(null);

  useEffect(() => {
    if (!purchaseOrderId) return;
    purchaseOrderService.getReconciliation(purchaseOrderId)
      .then(setData)
      .catch(() => setError('Failed to load reconciliation data.'))
      .finally(() => setLoading(false));
  }, [purchaseOrderId]);

  const currency = (n: number) => `₹${n.toLocaleString('en-IN', { minimumFractionDigits: 2 })}`;

  if (loading) return <div style={{ padding: '32px', color: 'var(--rs-neutral-600)' }}>Loading reconciliation…</div>;
  if (error || !data) return <div style={{ padding: '32px', color: 'var(--rs-danger)' }}>{error ?? 'Not found.'}</div>;

  return (
    <div style={{ padding: '32px', maxWidth: '1280px' }}>
      <button
        onClick={() => navigate(`/purchase-orders/${purchaseOrderId}`)}
        style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', background: 'none', border: 'none', cursor: 'pointer', padding: 0, marginBottom: '16px' }}
      >
        ← Back to {data.poNumber}
      </button>

      <div style={{ display: 'flex', alignItems: 'center', gap: '10px', marginBottom: '4px' }}>
        <h2 style={{ fontSize: '22px', fontWeight: '600', color: 'var(--rs-neutral-900)', margin: 0 }}>
          Reconciliation — {data.poNumber}
        </h2>
        <PurchaseOrderStatusBadge status={data.status} />
      </div>
      <p style={{ fontSize: '14px', color: 'var(--rs-neutral-600)', margin: '0 0 24px 0' }}>
        Ordered, received, billed and returned quantities, and cost variance, for each line.
        {data.isDirectPurchase && ' Direct purchase: ordered, received and billed together.'}
      </p>

      <div style={{ background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', overflowX: 'auto', marginBottom: '20px' }}>
        <table style={{ width: '100%', borderCollapse: 'collapse' }}>
          <thead>
            <tr style={{ background: 'var(--rs-neutral-100)' }}>
              {['SKU', 'Ordered', 'Received', 'Free', 'Pending', 'Billed', 'Not billed', 'Returned', 'Net in stock', 'Expected Cost', 'Avg Actual Cost', 'Variance'].map(h => (
                <th key={h} style={{ padding: '12px 16px', textAlign: 'left', fontSize: '12px', fontWeight: '600', color: 'var(--rs-neutral-600)', textTransform: 'uppercase', letterSpacing: '0.05em', borderBottom: '1px solid var(--rs-neutral-300)' }}>
                  {h}
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {data.lines.map((line, i) => (
              <tr key={line.purchaseOrderLineItemId} style={{ borderBottom: i < data.lines.length - 1 ? '1px solid var(--rs-neutral-300)' : 'none' }}>
                <td style={{ padding: '12px 16px', fontSize: '13px', color: 'var(--rs-neutral-900)', fontFamily: 'monospace' }}>{line.sku}</td>
                <td style={{ padding: '12px 16px', fontSize: '13px', color: 'var(--rs-neutral-900)' }}>{line.orderedQuantity}</td>
                <td style={{ padding: '12px 16px', fontSize: '13px', color: 'var(--rs-neutral-900)' }}>{line.receivedQuantity}</td>
                <td style={{ padding: '12px 16px', fontSize: '13px', color: 'var(--rs-neutral-900)' }} data-testid={`free-${line.sku}`}>{line.freeReceivedQuantity ?? 0}</td>
                <td style={{ padding: '12px 16px', fontSize: '13px' }}>
                  <span style={{ color: line.pendingQuantity > 0 ? 'var(--rs-warning)' : 'var(--rs-success)', fontWeight: 500 }}>
                    {line.pendingQuantity}
                  </span>
                </td>
                <td style={{ padding: '12px 16px', fontSize: '13px', color: 'var(--rs-neutral-900)' }} data-testid={`billed-${line.sku}`}>
                  {line.billedQuantity ?? 0}
                  {(line.billingOnHoldQuantity ?? 0) > 0 && (
                    <div style={{ fontSize: '11px', color: 'var(--rs-warning)' }}>{line.billingOnHoldQuantity} on hold</div>
                  )}
                </td>
                <td style={{ padding: '12px 16px', fontSize: '13px', color: (line.notBilledQuantity ?? 0) > 0 ? 'var(--rs-warning)' : 'var(--rs-neutral-900)' }} data-testid={`not-billed-${line.sku}`}>
                  {line.notBilledQuantity ?? 0}
                </td>
                <td style={{ padding: '12px 16px', fontSize: '13px', color: 'var(--rs-neutral-900)' }} data-testid={`returned-${line.sku}`}>{line.returnedQuantity ?? 0}</td>
                <td style={{ padding: '12px 16px', fontSize: '13px', color: 'var(--rs-neutral-900)', fontWeight: 500 }} data-testid={`net-${line.sku}`}>{line.netReceivedQuantity ?? line.receivedQuantity}</td>
                <td style={{ padding: '12px 16px', fontSize: '13px', color: 'var(--rs-neutral-900)' }}>{currency(line.expectedCostPrice)}</td>
                <td style={{ padding: '12px 16px', fontSize: '13px', color: 'var(--rs-neutral-900)' }}>
                  {line.averageActualCostPrice != null ? currency(line.averageActualCostPrice) : '—'}
                </td>
                <td style={{ padding: '12px 16px', fontSize: '13px', fontWeight: 500 }}>
                  <span style={{ color: line.costVarianceAmount > 0 ? 'var(--rs-danger)' : line.costVarianceAmount < 0 ? 'var(--rs-success)' : 'var(--rs-neutral-600)' }}>
                    {line.costVarianceAmount === 0 ? '—' : `${line.costVarianceAmount > 0 ? '+' : ''}${currency(line.costVarianceAmount)}`}
                  </span>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      <div style={{ display: 'flex', justifyContent: 'flex-end', alignItems: 'center', gap: '10px', background: 'var(--rs-neutral-100)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: '14px 20px' }}>
        <span style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', textTransform: 'uppercase', letterSpacing: '0.05em', fontWeight: 600 }}>
          Total Cost Variance
        </span>
        <span style={{ fontSize: '18px', fontWeight: 700, color: data.totalCostVariance > 0 ? 'var(--rs-danger)' : data.totalCostVariance < 0 ? 'var(--rs-success)' : 'var(--rs-neutral-900)' }}>
          {data.totalCostVariance === 0 ? currency(0) : `${data.totalCostVariance > 0 ? '+' : ''}${currency(data.totalCostVariance)}`}
        </span>
      </div>
    </div>
  );
}