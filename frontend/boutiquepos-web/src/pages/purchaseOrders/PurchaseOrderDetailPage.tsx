// src/pages/purchaseOrders/PurchaseOrderDetailPage.tsx
// Phase 9 — Full PO detail: lifecycle actions, line items, goods receipts, audit trail.
// Phase 10 UI/UX: colors switched to design tokens. Logic unchanged.

import { useEffect, useState, useCallback } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { purchaseOrderService } from '../../services/purchaseOrders/purchaseOrderService';
import { goodsReceiptService } from '../../services/purchaseOrders/goodsReceiptService';
import { PurchaseOrderStatusBadge } from '../../components/purchaseOrders/PurchaseOrderStatusBadge';
import type { PurchaseOrderDetail } from '../../types/purchaseOrder';
import type { GoodsReceiptListItem } from '../../types/goodsReceipt';
import type { AuditLogEntry } from '../../types/gst';

export default function PurchaseOrderDetailPage() {
  const { purchaseOrderId } = useParams<{ purchaseOrderId: string }>();
  const navigate = useNavigate();

  const [po, setPo]               = useState<PurchaseOrderDetail | null>(null);
  const [receipts, setReceipts]   = useState<GoodsReceiptListItem[]>([]);
  const [auditEntries, setAudit]  = useState<AuditLogEntry[]>([]);
  const [loading, setLoading]     = useState(true);
  const [error, setError]         = useState<string | null>(null);
  const [actionError, setActionError] = useState('');
  const [actionBusy, setActionBusy]   = useState(false);
  const [showCancelBox, setShowCancelBox] = useState(false);
  const [cancelReason, setCancelReason]   = useState('');

  const load = useCallback(async () => {
    if (!purchaseOrderId) return;
    setLoading(true);
    setError(null);
    try {
      const [detail, receiptList, audit] = await Promise.all([
        purchaseOrderService.getById(purchaseOrderId),
        goodsReceiptService.getAllForPurchaseOrder(purchaseOrderId),
        purchaseOrderService.getAuditTrail(purchaseOrderId).catch(() => ({ items: [], totalCount: 0, page: 1, pageSize: 0 })),
      ]);
      setPo(detail);
      setReceipts(receiptList);
      setAudit(audit.items);
    } catch {
      setError('Purchase order not found.');
    } finally {
      setLoading(false);
    }
  }, [purchaseOrderId]);

  useEffect(() => { load(); }, [load]);

  const runAction = async (fn: () => Promise<void>) => {
    setActionError('');
    setActionBusy(true);
    try {
      await fn();
      await load();
    } catch (err: any) {
      setActionError(err?.response?.data?.error ?? 'Action failed.');
    } finally {
      setActionBusy(false);
    }
  };

  const handleSubmit  = () => runAction(() => purchaseOrderService.submit(purchaseOrderId!));
  const handleApprove = () => runAction(() => purchaseOrderService.approve(purchaseOrderId!));
  const handleCancel  = () => runAction(async () => {
    await purchaseOrderService.cancel(purchaseOrderId!, cancelReason.trim() || undefined);
    setShowCancelBox(false);
    setCancelReason('');
  });

  // ── Styles ─────────────────────────────────────────────────────────────────

  const card: React.CSSProperties = {
    background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)',
    padding: '20px 24px', marginBottom: '20px',
  };
  const cardTitle: React.CSSProperties = {
    fontSize: '13px', fontWeight: '600', color: 'var(--rs-primary)',
    textTransform: 'uppercase', letterSpacing: '0.05em', marginBottom: '16px',
  };
  const row: React.CSSProperties = { display: 'flex', gap: '8px', marginBottom: '8px', fontSize: '14px' };
  const fieldLabel: React.CSSProperties = { color: 'var(--rs-neutral-600)', minWidth: '160px', flexShrink: 0 };
  const fieldValue: React.CSSProperties = { color: 'var(--rs-neutral-900)', fontWeight: '500' };
  const btn = (variant: 'primary' | 'default' | 'danger'): React.CSSProperties => ({
    padding: '8px 16px', borderRadius: 'var(--rs-radius)', fontSize: '14px', cursor: actionBusy ? 'not-allowed' : 'pointer',
    border: variant === 'default' ? '1px solid var(--rs-neutral-300)' : variant === 'danger' ? '1px solid var(--rs-danger)' : 'none',
    background: variant === 'primary' ? 'var(--rs-primary)' : 'var(--rs-white)',
    color: variant === 'primary' ? 'var(--rs-white)' : variant === 'danger' ? 'var(--rs-danger)' : 'var(--rs-neutral-900)',
    opacity: actionBusy ? 0.6 : 1,
  });
  const fmtDate = (d?: string) => d ? new Date(d).toLocaleDateString('en-IN', { day: '2-digit', month: 'short', year: 'numeric' }) : '—';
  const fmtDateTime = (d?: string) => d ? new Date(d).toLocaleString('en-IN', { day: '2-digit', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' }) : '—';
  const currency = (n: number) => `₹${n.toLocaleString('en-IN', { minimumFractionDigits: 2 })}`;

  if (loading) return <div style={{ padding: '32px', color: 'var(--rs-neutral-600)' }}>Loading purchase order…</div>;
  if (error || !po) return <div style={{ padding: '32px', color: 'var(--rs-danger)' }}>{error ?? 'Not found.'}</div>;

  const canEdit    = po.status === 'Draft';
  const canSubmit  = po.status === 'Draft';
  const canApprove = po.status === 'Submitted';
  const canCancel  = po.status === 'Draft' || po.status === 'Submitted' || po.status === 'Approved';
  const canReceive = po.status === 'Approved';

  return (
    <div style={{ padding: '32px', maxWidth: '960px' }}>
      <button
        onClick={() => navigate('/purchase-orders')}
        style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', background: 'none', border: 'none', cursor: 'pointer', padding: 0, marginBottom: '16px' }}
      >
        ← Back to purchase orders
      </button>

      {/* ── Header ── */}
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'flex-start', marginBottom: '20px' }}>
        <div>
          <div style={{ display: 'flex', alignItems: 'center', gap: '10px' }}>
            <h2 style={{ fontSize: '22px', fontWeight: '600', color: 'var(--rs-neutral-900)', margin: 0 }}>{po.poNumber}</h2>
            <PurchaseOrderStatusBadge status={po.status} />
          </div>
          <p style={{ fontSize: '14px', color: 'var(--rs-neutral-600)', margin: '4px 0 0 0' }}>{po.supplierName}</p>
        </div>

        <div style={{ display: 'flex', gap: '8px', flexWrap: 'wrap', justifyContent: 'flex-end' }}>
          {canEdit    && <button style={btn('default')} disabled={actionBusy} onClick={() => navigate(`/purchase-orders/${po.purchaseOrderId}/edit`)}>Edit</button>}
          {canSubmit  && <button style={btn('primary')} disabled={actionBusy} onClick={handleSubmit}>Submit for Approval</button>}
          {canApprove && <button style={btn('primary')} disabled={actionBusy} onClick={handleApprove}>Approve</button>}
          {canReceive && <button style={btn('primary')} disabled={actionBusy} onClick={() => navigate(`/purchase-orders/${po.purchaseOrderId}/receive`)}>Receive Goods</button>}
          {canCancel  && <button style={btn('danger')} disabled={actionBusy} onClick={() => setShowCancelBox(v => !v)}>Cancel PO</button>}
          <button style={btn('default')} disabled={actionBusy} onClick={() => navigate(`/purchase-orders/${po.purchaseOrderId}/reconciliation`)}>Reconciliation</button>
        </div>
      </div>

      {actionError && (
        <div style={{ background: 'var(--rs-danger-bg)', border: '1px solid var(--rs-danger)', borderRadius: 'var(--rs-radius)', padding: '12px 16px', color: 'var(--rs-danger)', marginBottom: '16px' }}>
          {actionError}
        </div>
      )}

      {showCancelBox && (
        <div style={{ ...card, borderColor: 'var(--rs-danger)' }}>
          <p style={cardTitle}>Cancel Purchase Order</p>
          <textarea
            value={cancelReason}
            onChange={e => setCancelReason(e.target.value)}
            placeholder="Reason for cancellation (optional)"
            rows={2}
            maxLength={500}
            style={{ width: '100%', padding: '8px 12px', borderRadius: 'var(--rs-radius)', border: '1px solid var(--rs-neutral-300)', fontSize: '14px', boxSizing: 'border-box', resize: 'vertical', marginBottom: '12px', background: 'var(--rs-white)', color: 'var(--rs-neutral-900)' }}
          />
          <div style={{ display: 'flex', gap: '8px' }}>
            <button style={btn('danger')} disabled={actionBusy} onClick={handleCancel}>Confirm Cancellation</button>
            <button style={btn('default')} disabled={actionBusy} onClick={() => setShowCancelBox(false)}>Never mind</button>
          </div>
        </div>
      )}

      {/* ── Summary Card ── */}
      <div style={card}>
        <p style={cardTitle}>Order Details</p>
        <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '0 24px' }}>
          <div style={row}><span style={fieldLabel}>Order Date</span><span style={fieldValue}>{fmtDate(po.orderDate)}</span></div>
          <div style={row}><span style={fieldLabel}>Expected Delivery</span><span style={fieldValue}>{fmtDate(po.expectedDeliveryDate)}</span></div>
          <div style={row}><span style={fieldLabel}>Total Expected Cost</span><span style={fieldValue}>{currency(po.totalExpectedCost)}</span></div>
          {po.remarks && <div style={row}><span style={fieldLabel}>Remarks</span><span style={fieldValue}>{po.remarks}</span></div>}
          {po.submittedAt && <div style={row}><span style={fieldLabel}>Submitted</span><span style={fieldValue}>{fmtDateTime(po.submittedAt)}</span></div>}
          {po.approvedAt && <div style={row}><span style={fieldLabel}>Approved</span><span style={fieldValue}>{fmtDateTime(po.approvedAt)}</span></div>}
          {po.closedAt && <div style={row}><span style={fieldLabel}>Closed</span><span style={fieldValue}>{fmtDateTime(po.closedAt)}</span></div>}
          {po.cancelledAt && <div style={row}><span style={fieldLabel}>Cancelled</span><span style={fieldValue}>{fmtDateTime(po.cancelledAt)}</span></div>}
          {po.cancellationReason && <div style={row}><span style={fieldLabel}>Cancellation Reason</span><span style={fieldValue}>{po.cancellationReason}</span></div>}
        </div>
      </div>

      {/* ── Line Items ── */}
      <div style={card}>
        <p style={cardTitle}>Line Items</p>
        <div style={{ overflowX: 'auto' }}>
          <table style={{ width: '100%', borderCollapse: 'collapse' }}>
            <thead>
              <tr>
                {['SKU', 'Ordered', 'Received', 'Pending', 'Expected Cost', 'Line Total'].map(h => (
                  <th key={h} style={{ padding: '8px 12px', textAlign: 'left', fontSize: '12px', fontWeight: '600', color: 'var(--rs-neutral-600)', textTransform: 'uppercase', letterSpacing: '0.05em', borderBottom: '1px solid var(--rs-neutral-300)' }}>{h}</th>
                ))}
              </tr>
            </thead>
            <tbody>
              {po.lineItems.map(li => (
                <tr key={li.purchaseOrderLineItemId} style={{ borderBottom: '1px solid var(--rs-neutral-300)' }}>
                  <td style={{ padding: '8px 12px', fontSize: '13px', color: 'var(--rs-neutral-900)', fontFamily: 'monospace' }}>{li.sku}</td>
                  <td style={{ padding: '8px 12px', fontSize: '13px', color: 'var(--rs-neutral-900)' }}>{li.orderedQuantity}</td>
                  <td style={{ padding: '8px 12px', fontSize: '13px', color: 'var(--rs-neutral-900)' }}>{li.receivedQuantity}</td>
                  <td style={{ padding: '8px 12px', fontSize: '13px' }}>
                    <span style={{ color: li.pendingQuantity > 0 ? 'var(--rs-warning)' : 'var(--rs-success)', fontWeight: 500 }}>{li.pendingQuantity}</span>
                  </td>
                  <td style={{ padding: '8px 12px', fontSize: '13px', color: 'var(--rs-neutral-900)' }}>{currency(li.expectedCostPrice)}</td>
                  <td style={{ padding: '8px 12px', fontSize: '13px', color: 'var(--rs-neutral-900)' }}>{currency(li.lineTotal)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>

      {/* ── Goods Receipts ── */}
      <div style={card}>
        <p style={cardTitle}>Goods Receipts</p>
        {receipts.length === 0 && (
          <p style={{ color: 'var(--rs-neutral-600)', fontSize: '14px' }}>No goods have been received against this purchase order yet.</p>
        )}
        {receipts.length > 0 && (
          <div style={{ overflowX: 'auto' }}>
            <table style={{ width: '100%', borderCollapse: 'collapse' }}>
              <thead>
                <tr>
                  {['Receipt #', 'Received Date', 'Lines', 'Total Qty', 'Remarks'].map(h => (
                    <th key={h} style={{ padding: '8px 12px', textAlign: 'left', fontSize: '12px', fontWeight: '600', color: 'var(--rs-neutral-600)', textTransform: 'uppercase', letterSpacing: '0.05em', borderBottom: '1px solid var(--rs-neutral-300)' }}>{h}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {receipts.map(gr => (
                  <tr
                    key={gr.goodsReceiptId}
                    style={{ borderBottom: '1px solid var(--rs-neutral-300)', cursor: 'pointer' }}
                    onClick={() => navigate(`/goods-receipts/${gr.goodsReceiptId}`)}
                  >
                    <td style={{ padding: '8px 12px', fontSize: '13px', color: 'var(--rs-neutral-600)', fontFamily: 'monospace' }}>{gr.receiptNumber}</td>
                    <td style={{ padding: '8px 12px', fontSize: '13px', color: 'var(--rs-neutral-900)' }}>{fmtDate(gr.receivedDate)}</td>
                    <td style={{ padding: '8px 12px', fontSize: '13px', color: 'var(--rs-neutral-900)' }}>{gr.lineItemCount}</td>
                    <td style={{ padding: '8px 12px', fontSize: '13px', color: 'var(--rs-neutral-900)' }}>{gr.totalReceivedQuantity}</td>
                    <td style={{ padding: '8px 12px', fontSize: '13px', color: 'var(--rs-neutral-900)' }}>{gr.remarks ?? '—'}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>

      {/* ── Audit Trail ── */}
      <div style={card}>
        <p style={cardTitle}>Audit Trail</p>
        {auditEntries.length === 0 && (
          <p style={{ color: 'var(--rs-neutral-600)', fontSize: '14px' }}>No audit history yet.</p>
        )}
        {auditEntries.length > 0 && (
          <div style={{ display: 'flex', flexDirection: 'column', gap: '10px' }}>
            {auditEntries.map(entry => (
              <div key={entry.id} style={{ fontSize: '13px', borderBottom: '1px solid var(--rs-neutral-300)', paddingBottom: '8px' }}>
                <span style={{ color: 'var(--rs-neutral-900)', fontWeight: 500 }}>{entry.description}</span>
                <div style={{ color: 'var(--rs-neutral-600)', fontSize: '12px', marginTop: '2px' }}>
                  {fmtDateTime(entry.occurredAt)} · {entry.userRole}
                </div>
              </div>
            ))}
          </div>
        )}
      </div>
    </div>
  );
}