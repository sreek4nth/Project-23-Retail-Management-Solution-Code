// src/pages/purchaseOrders/GoodsReceiptDetailPage.tsx
// Phase 9 — Read-only view of a single goods receipt event.
// Phase 10 UI/UX: colors switched to design tokens. Logic unchanged.

import { useEffect, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { goodsReceiptService } from '../../services/purchaseOrders/goodsReceiptService';
import type { GoodsReceiptDetail } from '../../types/goodsReceipt';
import { useAuth } from '../../auth/useAuth';
import PurchaseReturnCard from '../../components/purchaseReturns/PurchaseReturnCard';

export default function GoodsReceiptDetailPage() {
  const { goodsReceiptId } = useParams<{ goodsReceiptId: string }>();
  const navigate = useNavigate();

  const [gr, setGr]           = useState<GoodsReceiptDetail | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError]     = useState<string | null>(null);
  const { user } = useAuth();
  const isOwnerOrManager =
    user?.role === 'BoutiqueOwner' || user?.role === 'StoreManager' || user?.role === 'SuperAdmin';

  useEffect(() => {
    if (!goodsReceiptId) return;
    goodsReceiptService.getById(goodsReceiptId)
      .then(setGr)
      .catch(() => setError('Goods receipt not found.'))
      .finally(() => setLoading(false));
  }, [goodsReceiptId]);

  const card: React.CSSProperties = {
    background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)',
    padding: '20px 24px', marginBottom: '20px',
  };
  const cardTitle: React.CSSProperties = {
    fontSize: '13px', fontWeight: '600', color: 'var(--rs-primary)',
    textTransform: 'uppercase', letterSpacing: '0.05em', marginBottom: '16px',
  };
  const fmtDate = (d?: string) => d ? new Date(d).toLocaleDateString('en-IN', { day: '2-digit', month: 'short', year: 'numeric' }) : '—';
  const currency = (n: number) => `₹${n.toLocaleString('en-IN', { minimumFractionDigits: 2 })}`;

  if (loading) return <div style={{ padding: '32px', color: 'var(--rs-neutral-600)' }}>Loading…</div>;
  if (error || !gr) return <div style={{ padding: '32px', color: 'var(--rs-danger)' }}>{error ?? 'Not found.'}</div>;

  return (
    <div className="ui-page rms-legacy" style={{ maxWidth: '800px' }}>
      <button
        onClick={() => navigate(`/purchase-orders/${gr.purchaseOrderId}`)}
        style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', background: 'none', border: 'none', cursor: 'pointer', padding: 0, marginBottom: '16px' }}
      >
        ← Back to {gr.poNumber}
      </button>

      <div className="ui-head">
        <div>
          <h2 className="ui-title">{gr.receiptNumber}</h2>
          <p className="ui-sub">
            Against {gr.poNumber} · Received {fmtDate(gr.receivedDate)}
            {gr.receivingLabel && <> · Received at {gr.receivingLabel}</>}
          </p>
        </div>
        {/* C4 Step 2 — supplier bill posting, matched against this receipt (owner/manager). */}
        {isOwnerOrManager && (
        <button
          onClick={() => navigate(`/goods-receipts/${gr.goodsReceiptId}/post-supplier-bill`)}
          data-testid="open-post-supplier-bill"
          className="ui-button is-primary"
        >
          Post Supplier Bill
        </button>
        )}
      </div>

      {gr.remarks && (
        <div style={card}>
          <p style={cardTitle}>Remarks</p>
          <p style={{ fontSize: '14px', color: 'var(--rs-neutral-900)', margin: 0 }}>{gr.remarks}</p>
        </div>
      )}

      <div style={card}>
        <p style={cardTitle}>Line Items</p>
        <table className="ui-table">
          <thead>
            <tr>
              {['SKU', 'Received Qty', 'Actual Cost', 'Quality Remarks'].map(h => (
                <th key={h}>{h}</th>
              ))}
            </tr>
          </thead>
          <tbody>
            {gr.lineItems.map(li => (
              <tr key={li.purchaseOrderLineItemId}>
                <td style={{ fontFamily: 'monospace' }}>{li.sku}</td>
                <td>{li.receivedQuantity}</td>
                <td>{currency(li.actualCostPrice)}</td>
                <td>{li.qualityRemarks ?? '—'}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      {/* C4 final run, G-04 — return goods from this receipt to the supplier (owner/manager). */}
      {isOwnerOrManager && <PurchaseReturnCard goodsReceiptId={gr.goodsReceiptId} />}
    </div>
  );
}