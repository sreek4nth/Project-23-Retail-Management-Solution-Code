// src/pages/returns/ReturnDetailPage.tsx
// Phase 5 — Full audit view. Also inline refund recording for Pending returns.
// Phase 10 UI/UX: rewritten from non-functional Tailwind classes to real inline
// styles using design tokens. All logic, refund flow, and data unchanged.

import { useState, useEffect } from 'react';
import { useParams, useNavigate, useLocation } from 'react-router-dom';
import RefundModeCapture from '../../components/returns/RefundModeCapture';
import { returnsService } from '../../services/returns/returnsService';
import { getApiError } from '../../api/apiError';
import { useAuth } from '../../auth/useAuth';
import type { ReturnDetail, RefundMode, ResolveUnknownRefundTargetState, ConfirmUpiRefundTargetStatus } from '../../types/returns';

const STATUS_BADGE: Record<string, { bg: string; color: string }> = {
  Pending:  { bg: 'var(--rs-warning-bg)', color: 'var(--rs-warning)' },
  Approved: { bg: 'var(--rs-info-bg)',    color: 'var(--rs-info)' },
  Refunded: { bg: 'var(--rs-success-bg)', color: 'var(--rs-success)' },
  Completed: { bg: 'var(--rs-success-bg)', color: 'var(--rs-success)' },
};

// C4: amount still payable on Pending reservations (Unknown lines need a manager).
function pendingReservedAmount(d: ReturnDetail): number {
  return (d.reservations ?? [])
    .filter(r => r.state === 'Pending')
    .reduce((s, r) => s + r.reservedAmount, 0);
}

function formatMoney(n: number) {
  return `₹${n.toLocaleString('en-IN', { minimumFractionDigits: 2 })}`;
}

export default function ReturnDetailPage() {
  const { id }   = useParams<{ id: string }>();
  const navigate = useNavigate();
  const location = useLocation();
  const justCreated = (location.state as { justCreated?: boolean } | null)?.justCreated;
  const { user } = useAuth();
  const canResolveUnknownRefund = ['StoreManager', 'BoutiqueOwner', 'SuperAdmin'].includes(user?.role ?? '');

  const [detail, setDetail]             = useState<ReturnDetail | null>(null);
  const [loading, setLoading]           = useState(true);
  const [error, setError]               = useState<string | null>(null);

  const [refundMode, setRefundMode]     = useState<RefundMode | ''>('');
  const [refundAmount, setRefundAmount] = useState(0);
  const [refundRef, setRefundRef]       = useState('');
  const [refunding, setRefunding]       = useState(false);
  const [refundError, setRefundError]   = useState<string | null>(null);

  const [resolutionTargetId, setResolutionTargetId] = useState<string | null>(null);
  const [resolutionTargetState, setResolutionTargetState] = useState<ResolveUnknownRefundTargetState>('Settled');
  const [resolutionReason, setResolutionReason] = useState('');
  const [resolutionRefundMode, setResolutionRefundMode] = useState<RefundMode | ''>('');
  const [resolutionReference, setResolutionReference] = useState('');
  const [resolvingReservationId, setResolvingReservationId] = useState<string | null>(null);
  const [resolutionError, setResolutionError] = useState<string | null>(null);

  // C4 P1-E: manager confirmation of a PendingConfirmation UPI refund.
  const [confirmUpiTargetId, setConfirmUpiTargetId] = useState<string | null>(null);
  const [confirmUpiTargetStatus, setConfirmUpiTargetStatus] = useState<ConfirmUpiRefundTargetStatus>('Confirmed');
  const [confirmUpiNote, setConfirmUpiNote] = useState('');
  const [confirmingUpiId, setConfirmingUpiId] = useState<string | null>(null);
  const [confirmUpiError, setConfirmUpiError] = useState<string | null>(null);

  useEffect(() => {
    if (!id) return;
    returnsService.getReturnById(id)
      .then(d => {
        setDetail(d);
        setRefundAmount((d.reservations ?? []).length > 0 ? pendingReservedAmount(d) : d.totalRefundableAmount);
      })
      .catch(() => setError('Return not found.'))
      .finally(() => setLoading(false));
  }, [id]);

  const handleRecordRefund = async () => {
    if (!id || !detail || refundMode === '') return;
    setRefunding(true);
    setRefundError(null);
    try {
      if ((detail.reservations ?? []).length > 0) {
        // C4: settle every pending line for exactly its reserved amount.
        await returnsService.settleReturn(id, {
          refundMode: refundMode as RefundMode,
          referenceNumber: refundMode === 'UPI' ? refundRef : undefined,
        });
      } else {
        // Legacy (pre-C4) return without reservations.
        await returnsService.recordRefund(id, {
          refundMode: refundMode as RefundMode,
          refundAmount,
          referenceNumber: refundMode === 'UPI' ? refundRef : undefined,
        });
      }
      const updated = await returnsService.getReturnById(id);
      setDetail(updated);
      setRefundAmount(pendingReservedAmount(updated));
    } catch (err: unknown) {
      setRefundError(getApiError(err, 'Refund recording failed.').message);
    } finally {
      setRefunding(false);
    }
  };

  const handleResolveUnknownRefund = async (reservationId: string, reservedAmount: number) => {
    if (!id || !resolutionReason.trim() || resolutionReason.trim().length > 500) {
      setResolutionError('Enter a resolution reason (maximum 500 characters).');
      return;
    }

    if (resolutionTargetState === 'Settled') {
      if (!resolutionRefundMode) {
        setResolutionError('Select the refund method used to pay the customer.');
        return;
      }
      if (resolutionRefundMode === 'UPI' && !resolutionReference.trim()) {
        setResolutionError('Enter the UPI reference number.');
        return;
      }
    }

    setResolvingReservationId(reservationId);
    setResolutionError(null);

    try {
      await returnsService.resolveUnknownRefund({
        refundReservationId: reservationId,
        targetState: resolutionTargetState,
        resolutionReason: resolutionReason.trim(),
        ...(resolutionTargetState === 'Settled'
          ? {
              refundMode: resolutionRefundMode as RefundMode,
              refundAmount: reservedAmount,
              referenceNumber: resolutionRefundMode === 'UPI' ? resolutionReference.trim() : undefined,
            }
          : {}),
      });

      const updated = await returnsService.getReturnById(id);
      setDetail(updated);
      setRefundAmount(pendingReservedAmount(updated));
      setResolutionTargetId(null);
      setResolutionTargetState('Settled');
      setResolutionReason('');
      setResolutionRefundMode('');
      setResolutionReference('');
    } catch (err: unknown) {
      setResolutionError(getApiError(err, 'Unknown refund resolution failed.').message);
    } finally {
      setResolvingReservationId(null);
    }
  };

  // C4 P1-E: a UPI reference number alone is never proof the customer received
  // the money - this records a manager's independent verification.
  const handleConfirmUpiRefund = async (refundTransactionId: string) => {
    if (!id || !confirmUpiNote.trim()) {
      setConfirmUpiError('Enter what you checked and what it showed (required).');
      return;
    }
    setConfirmingUpiId(refundTransactionId);
    setConfirmUpiError(null);
    try {
      await returnsService.confirmUpiRefund({
        refundTransactionId,
        targetStatus: confirmUpiTargetStatus,
        note: confirmUpiNote.trim(),
      });
      const updated = await returnsService.getReturnById(id);
      setDetail(updated);
      setConfirmUpiTargetId(null);
      setConfirmUpiTargetStatus('Confirmed');
      setConfirmUpiNote('');
    } catch (err: unknown) {
      setConfirmUpiError(getApiError(err, 'Confirmation failed.').message);
    } finally {
      setConfirmingUpiId(null);
    }
  };

  if (loading) return <div style={{ padding: '32px', textAlign: 'center', fontSize: '13px', color: 'var(--rs-neutral-600)' }}>Loading return…</div>;
  if (error || !detail) return <div style={{ padding: '32px', textAlign: 'center', fontSize: '13px', color: 'var(--rs-danger)' }}>{error ?? 'Not found.'}</div>;

  const statusBadge = STATUS_BADGE[detail.status] ?? { bg: 'var(--rs-neutral-100)', color: 'var(--rs-neutral-600)' };

  const cardStyle: React.CSSProperties = { background: 'var(--rs-white)', borderRadius: 'var(--rs-radius)', border: '1px solid var(--rs-neutral-300)' };
  const badgePill: React.CSSProperties = { fontSize: '12px', fontWeight: 600, padding: '2px 10px', borderRadius: '12px' };

  return (
    <div style={{ maxWidth: '840px', margin: '0 auto', padding: '32px 16px', display: 'flex', flexDirection: 'column', gap: '24px' }}>
      {/* Header */}
      <div style={{ display: 'flex', alignItems: 'center', gap: '12px', flexWrap: 'wrap' }}>
        <button onClick={() => navigate(-1)} style={{ background: 'none', border: 'none', color: 'var(--rs-neutral-600)', cursor: 'pointer', fontSize: '14px', padding: 0 }}>← Back</button>
        <h1 style={{ fontSize: '20px', fontWeight: 700, color: 'var(--rs-neutral-900)', margin: 0 }}>Return Detail</h1>
        <span style={{ ...badgePill, background: statusBadge.bg, color: statusBadge.color }}>{detail.status}</span>
        {detail.isExchange && (
          <span style={{ ...badgePill, background: 'var(--rs-info-bg)', color: 'var(--rs-info)' }}>Exchange</span>
        )}
      </div>

      {justCreated && (
        <div style={{ background: 'var(--rs-success-bg)', border: '1px solid var(--rs-success)', borderRadius: 'var(--rs-radius)', padding: '12px 16px', fontSize: '13px', color: 'var(--rs-success)' }}>
          {(detail.duesLowered ?? 0) > 0 && (detail.moneyRefundable ?? detail.totalRefundableAmount) <= 0
            ? <span data-testid="return-done-dues">Return processed. The goods lowered the dues still owed on this bill; no money is paid back.</span>
            : <>Return processed successfully. Record a refund below to complete the flow.</>}
        </div>
      )}

      {/* Meta */}
      <div style={{ ...cardStyle, padding: '24px', display: 'grid', gridTemplateColumns: 'repeat(3, 1fr)', gap: '16px', fontSize: '13px' }}>
        <div>
          <p style={{ fontSize: '11px', color: 'var(--rs-neutral-600)', margin: '0 0 2px 0' }}>Invoice</p>
          <p style={{ fontWeight: 500, color: 'var(--rs-neutral-900)', margin: 0 }}>{detail.invoiceNumber || '—'}</p>
        </div>
        <div>
          <p style={{ fontSize: '11px', color: 'var(--rs-neutral-600)', margin: '0 0 2px 0' }}>Return date</p>
          <p style={{ fontWeight: 500, color: 'var(--rs-neutral-900)', margin: 0 }}>{new Date(detail.returnDate).toLocaleDateString('en-IN')}</p>
        </div>
        <div>
          {(detail.duesLowered ?? 0) > 0 ? (
            // W5.1-4 (F-47): a return on a bill still owed on first lowers those dues; only the rest is money back.
            <div data-testid="return-detail-dues">
              <p style={{ fontSize: '11px', color: 'var(--rs-neutral-600)', margin: '0 0 2px 0' }}>Goods value {formatMoney(detail.totalRefundableAmount)}</p>
              <p style={{ fontSize: '12px', color: 'var(--rs-neutral-900)', margin: '0 0 2px 0' }}>Lowered the dues still owed: {formatMoney(detail.duesLowered ?? 0)}</p>
              <p style={{ fontSize: '11px', color: 'var(--rs-neutral-600)', margin: '0 0 2px 0' }}>Money to pay back</p>
              <p style={{ fontWeight: 600, color: 'var(--rs-primary)', margin: 0 }}>{formatMoney(detail.moneyRefundable ?? 0)}</p>
            </div>
          ) : (
            <>
              <p style={{ fontSize: '11px', color: 'var(--rs-neutral-600)', margin: '0 0 2px 0' }}>Refundable amount</p>
              <p style={{ fontWeight: 600, color: 'var(--rs-primary)', margin: 0 }}>{formatMoney(detail.totalRefundableAmount)}</p>
            </>
          )}
        </div>
        <div style={{ gridColumn: 'span 3' }}>
          <p style={{ fontSize: '11px', color: 'var(--rs-neutral-600)', margin: '0 0 2px 0' }}>Sale ID</p>
          <p style={{ fontFamily: 'monospace', fontSize: '12px', color: 'var(--rs-neutral-600)', margin: 0, wordBreak: 'break-all' }}>{detail.originalSaleId}</p>
        </div>
        <div style={{ gridColumn: 'span 3' }}>
          <p style={{ fontSize: '11px', color: 'var(--rs-neutral-600)', margin: '0 0 2px 0' }}>Return reason</p>
          <p style={{ color: 'var(--rs-neutral-900)', margin: 0 }}>{detail.returnReason}</p>
        </div>
        {detail.notes && (
          <div style={{ gridColumn: 'span 3' }}>
            <p style={{ fontSize: '11px', color: 'var(--rs-neutral-600)', margin: '0 0 2px 0' }}>Notes</p>
            <p style={{ color: 'var(--rs-neutral-900)', margin: 0 }}>{detail.notes}</p>
          </div>
        )}
      </div>

      {/* Returned items */}
      <div style={{ ...cardStyle, overflowX: 'auto' }}>
        <div style={{ padding: '16px 24px', borderBottom: '1px solid var(--rs-neutral-300)' }}>
          <h2 style={{ fontSize: '15px', fontWeight: 600, color: 'var(--rs-neutral-900)', margin: 0 }}>Returned Items</h2>
        </div>
        <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '14px' }}>
          <thead>
            <tr style={{ background: 'var(--rs-neutral-100)', borderBottom: '1px solid var(--rs-neutral-300)' }}>
              {['Product', 'Qty', 'Unit price', 'Line total'].map((h, i) => (
                <th key={h} style={{ textAlign: i === 0 ? 'left' : 'right', padding: '12px 16px', fontWeight: 600, color: 'var(--rs-neutral-600)', fontSize: '12px', textTransform: 'uppercase' }}>{h}</th>
              ))}
            </tr>
          </thead>
          <tbody>
            {detail.items.map((item, index) => (
              <tr key={item.saleReturnItemId} style={{ borderBottom: index < detail.items.length - 1 ? '1px solid var(--rs-neutral-300)' : 'none' }}>
                <td style={{ padding: '12px 16px' }}>
                  <p style={{ fontWeight: 500, color: 'var(--rs-neutral-900)', margin: 0 }}>{item.productName}</p>
                  <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', margin: '2px 0 0 0' }}>
                    {item.sku}
                    {item.size  && ` / ${item.size}`}
                    {item.color && ` / ${item.color}`}
                  </p>
                </td>
                <td style={{ padding: '12px 16px', textAlign: 'right', color: 'var(--rs-neutral-900)' }}>{item.returnQuantity}</td>
                <td style={{ padding: '12px 16px', textAlign: 'right', color: 'var(--rs-neutral-900)' }}>{formatMoney(item.unitPrice)}</td>
                <td style={{ padding: '12px 16px', textAlign: 'right', fontWeight: 600, color: 'var(--rs-neutral-900)' }}>{formatMoney(item.lineTotal)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      {/* Exchange details */}
      {detail.exchange && (
        <div style={{ background: 'var(--rs-info-bg)', border: '1px solid var(--rs-info)', borderRadius: 'var(--rs-radius)', padding: '20px', fontSize: '13px' }}>
          <h2 style={{ fontWeight: 600, color: 'var(--rs-info)', margin: '0 0 12px 0', fontSize: '14px' }}>
            Exchange — Replacement Issued
            {detail.exchange.isLegacyExchange && (
              <span style={{ marginLeft: '8px', fontSize: '11px', fontWeight: 600, padding: '2px 8px', borderRadius: '999px', background: 'var(--rs-warning-bg)', color: 'var(--rs-warning)' }}>
                Legacy exchange — processed before full accounting support
              </span>
            )}
          </h2>
          <div style={{ display: 'grid', gridTemplateColumns: 'repeat(2, 1fr)', gap: '12px' }}>
            <div>
              <p style={{ fontSize: '11px', color: 'var(--rs-info)', opacity: 0.8, margin: '0 0 2px 0' }}>Replacement product</p>
              <p style={{ fontWeight: 500, color: 'var(--rs-info)', margin: 0 }}>{detail.exchange.replacementProductName}</p>
              <p style={{ fontSize: '11px', color: 'var(--rs-info)', opacity: 0.8, margin: '2px 0 0 0' }}>{detail.exchange.replacementSku}</p>
            </div>
            <div>
              <p style={{ fontSize: '11px', color: 'var(--rs-info)', opacity: 0.8, margin: '0 0 2px 0' }}>Quantity issued</p>
              <p style={{ fontWeight: 500, color: 'var(--rs-info)', margin: 0 }}>{detail.exchange.replacementQuantity}</p>
            </div>
            <div>
              <p style={{ fontSize: '11px', color: 'var(--rs-info)', opacity: 0.8, margin: '0 0 2px 0' }}>Replacement value</p>
              <p style={{ fontWeight: 500, color: 'var(--rs-info)', margin: 0 }}>
                {formatMoney(detail.exchange.replacementQuantity * detail.exchange.replacementUnitPrice)}
              </p>
            </div>
            <div>
              <p style={{ fontSize: '11px', color: 'var(--rs-info)', opacity: 0.8, margin: '0 0 2px 0' }}>Difference</p>
              <p style={{
                fontWeight: 600, margin: 0,
                color: detail.exchange.differenceAmount > 0 ? 'var(--rs-warning)' : detail.exchange.differenceAmount < 0 ? 'var(--rs-success)' : 'var(--rs-info)',
              }}>
                {detail.exchange.differenceAmount === 0 ? 'Even' : formatMoney(Math.abs(detail.exchange.differenceAmount))}
                {detail.exchange.differenceAmount > 0 && ' (customer owes)'}
                {detail.exchange.differenceAmount < 0 && ' (store owes)'}
              </p>
            </div>
          </div>
        </div>
      )}

      {/* Refund details - C4: one refund per settled line. C4 P1-E: a Confirmed
          amount is money actually out; a PendingConfirmation UPI amount is only
          a recorded attempt and must not be read as paid. */}
      {(detail.refunds ?? []).length > 0 && (
        <div style={{ background: 'var(--rs-success-bg)', border: '1px solid var(--rs-success)', borderRadius: 'var(--rs-radius)', padding: '20px', fontSize: '13px' }}>
          <h2 style={{ fontWeight: 600, color: 'var(--rs-success)', margin: '0 0 4px 0', fontSize: '14px' }}>
            Refund{detail.refunds.length > 1 ? 's' : ''} Recorded — {formatMoney(detail.refundedAmount)} confirmed
          </h2>
          {detail.pendingConfirmationAmount > 0 && (
            <p style={{ margin: '0 0 12px 0', fontSize: '12px', color: 'var(--rs-warning)', fontWeight: 600 }}>
              + {formatMoney(detail.pendingConfirmationAmount)} recorded via UPI, not yet confirmed received
            </p>
          )}
          {detail.exchangeCreditAppliedAmount > 0 && (
            <p style={{ margin: '0 0 12px 0', fontSize: '12px', color: 'var(--rs-info)', fontWeight: 600 }}>
              {formatMoney(detail.exchangeCreditAppliedAmount)} applied as exchange credit toward the replacement sale (not paid back to the customer)
            </p>
          )}
          <div style={{ display: 'flex', flexDirection: 'column', gap: '10px' }}>
            {detail.refunds.map(rf => {
              const confirmBadge = rf.confirmationStatus === 'Confirmed'
                ? { label: 'Confirmed', bg: 'var(--rs-success-bg)', color: 'var(--rs-success)' }
                : rf.confirmationStatus === 'FailedConfirmation'
                  ? { label: 'Not received', bg: 'var(--rs-danger-bg)', color: 'var(--rs-danger)' }
                  : { label: 'Pending confirmation', bg: 'var(--rs-warning-bg)', color: 'var(--rs-warning)' };
              return (
              <div key={rf.refundTransactionId} style={{ display: 'flex', flexDirection: 'column', gap: '8px', paddingBottom: '8px', borderBottom: '1px solid var(--rs-success)' }}>
                <div style={{ display: 'grid', gridTemplateColumns: 'repeat(4, 1fr)', gap: '12px' }}>
                  <div>
                    <p style={{ fontSize: '11px', color: 'var(--rs-success)', opacity: 0.8, margin: '0 0 2px 0' }}>Mode</p>
                    <p style={{ fontWeight: 500, color: 'var(--rs-success)', margin: 0 }}>{rf.refundMode}</p>
                  </div>
                  <div>
                    <p style={{ fontSize: '11px', color: 'var(--rs-success)', opacity: 0.8, margin: '0 0 2px 0' }}>Amount</p>
                    <p style={{ fontWeight: 600, color: 'var(--rs-success)', margin: 0 }}>{formatMoney(rf.refundAmount)}</p>
                  </div>
                  <div>
                    <p style={{ fontSize: '11px', color: 'var(--rs-success)', opacity: 0.8, margin: '0 0 2px 0' }}>Reference</p>
                    <p style={{ fontWeight: 500, color: 'var(--rs-success)', margin: 0 }}>{rf.referenceNumber ?? '—'}</p>
                  </div>
                  <div>
                    <p style={{ fontSize: '11px', color: 'var(--rs-success)', opacity: 0.8, margin: '0 0 2px 0' }}>Refunded at</p>
                    <p style={{ color: 'var(--rs-success)', margin: 0 }}>{new Date(rf.refundedAt).toLocaleString('en-IN')}</p>
                  </div>
                </div>
                <div style={{ display: 'flex', alignItems: 'center', gap: '10px', flexWrap: 'wrap' }}>
                  <span style={{ fontSize: '11px', fontWeight: 600, padding: '2px 10px', borderRadius: '12px', background: confirmBadge.bg, color: confirmBadge.color }}>
                    {confirmBadge.label}
                  </span>
                  {rf.confirmationNote && (
                    <span style={{ fontSize: '11px', color: 'var(--rs-neutral-600)' }}>{rf.confirmationNote}</span>
                  )}
                  {rf.confirmationStatus === 'PendingConfirmation' && canResolveUnknownRefund && (
                    <button
                      type="button"
                      disabled={confirmingUpiId !== null}
                      onClick={() => {
                        setConfirmUpiTargetId(confirmUpiTargetId === rf.refundTransactionId ? null : rf.refundTransactionId);
                        setConfirmUpiTargetStatus('Confirmed');
                        setConfirmUpiNote('');
                        setConfirmUpiError(null);
                      }}
                      style={{ padding: '4px 10px', border: '1px solid var(--rs-primary)', borderRadius: 'var(--rs-radius)', background: 'var(--rs-white)', color: 'var(--rs-primary)', cursor: 'pointer', fontSize: '11px', fontWeight: 600 }}
                    >
                      {confirmUpiTargetId === rf.refundTransactionId ? 'Close' : 'Verify UPI payment'}
                    </button>
                  )}
                </div>

                {rf.confirmationStatus === 'PendingConfirmation' && canResolveUnknownRefund && confirmUpiTargetId === rf.refundTransactionId && (
                  <div style={{ background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: '12px', display: 'flex', flexDirection: 'column', gap: '10px' }}>
                    <div>
                      <label style={{ display: 'block', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-700)', marginBottom: '6px' }}>What did you verify?</label>
                      <select
                        value={confirmUpiTargetStatus}
                        onChange={e => { setConfirmUpiTargetStatus(e.target.value as ConfirmUpiRefundTargetStatus); setConfirmUpiError(null); }}
                        style={{ width: '100%', padding: '10px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', background: 'var(--rs-white)', color: 'var(--rs-neutral-900)' }}
                      >
                        <option value="Confirmed">Confirmed - money reached the customer</option>
                        <option value="FailedConfirmation">Not received - money did not reach the customer</option>
                      </select>
                    </div>
                    <div>
                      <label style={{ display: 'block', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-700)', marginBottom: '6px' }}>Verification note * (what you checked, and what it showed)</label>
                      <textarea
                        value={confirmUpiNote}
                        onChange={e => setConfirmUpiNote(e.target.value)}
                        maxLength={500}
                        rows={2}
                        placeholder="e.g. UPI app shows credit of this amount against this reference"
                        style={{ width: '100%', boxSizing: 'border-box', padding: '10px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', resize: 'vertical' }}
                      />
                    </div>
                    {confirmUpiError && (
                      <div role="alert" style={{ color: 'var(--rs-danger)', fontSize: '12px' }}>{confirmUpiError}</div>
                    )}
                    <button
                      type="button"
                      disabled={confirmingUpiId !== null || !confirmUpiNote.trim()}
                      onClick={() => handleConfirmUpiRefund(rf.refundTransactionId)}
                      style={{ padding: '10px 14px', border: 'none', borderRadius: 'var(--rs-radius)', background: confirmingUpiId === rf.refundTransactionId ? 'var(--rs-neutral-300)' : 'var(--rs-primary)', color: 'var(--rs-white)', fontWeight: 600, cursor: confirmingUpiId !== null ? 'not-allowed' : 'pointer' }}
                    >
                      {confirmingUpiId === rf.refundTransactionId ? 'Saving…' : `Record as ${confirmUpiTargetStatus === 'Confirmed' ? 'confirmed' : 'not received'}`}
                    </button>
                  </div>
                )}
              </div>
              );
            })}
          </div>
        </div>
      )}

      {/* C4: manager-only resolution for refund reservations with an Unknown outcome */}
      {(detail.reservations ?? []).some(r => r.state === 'Unknown') && (
        <section style={{ background: 'var(--rs-warning-bg)', border: '1px solid var(--rs-warning)', borderRadius: 'var(--rs-radius)', padding: '16px', display: 'flex', flexDirection: 'column', gap: '14px' }}>
          <div role="status" style={{ fontSize: '13px', color: 'var(--rs-warning)' }}>
            Refund status unknown for {detail.reservations.filter(r => r.state === 'Unknown').length} line(s).
            The amount remains reserved until a manager verifies whether the customer actually received the refund.
          </div>

          {detail.reservations.filter(r => r.state === 'Unknown').map(reservation => (
            <div key={reservation.refundReservationId} style={{ background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: '16px', display: 'flex', flexDirection: 'column', gap: '12px' }}>
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: '12px', flexWrap: 'wrap' }}>
                <div>
                  <p style={{ margin: 0, fontSize: '13px', fontWeight: 600, color: 'var(--rs-neutral-900)' }}>Unknown refund reservation</p>
                  <p style={{ margin: '4px 0 0', fontSize: '12px', color: 'var(--rs-neutral-600)' }}>
                    Reserved amount: <strong>{formatMoney(reservation.reservedAmount)}</strong>
                    {' · '}Quantity: {reservation.reservedQuantity}
                  </p>
                </div>
                {canResolveUnknownRefund && (
                  <button
                    type="button"
                    disabled={resolvingReservationId !== null}
                    onClick={() => {
                      setResolutionTargetId(resolutionTargetId === reservation.refundReservationId ? null : reservation.refundReservationId);
                      setResolutionTargetState('Settled');
                      setResolutionReason('');
                      setResolutionRefundMode('');
                      setResolutionReference('');
                      setResolutionError(null);
                    }}
                    style={{ padding: '8px 12px', border: '1px solid var(--rs-primary)', borderRadius: 'var(--rs-radius)', background: 'var(--rs-white)', color: 'var(--rs-primary)', cursor: 'pointer', fontSize: '12px', fontWeight: 600 }}
                  >
                    {resolutionTargetId === reservation.refundReservationId ? 'Close resolution' : 'Resolve refund'}
                  </button>
                )}
              </div>

              {canResolveUnknownRefund && resolutionTargetId === reservation.refundReservationId && (
                <div style={{ borderTop: '1px solid var(--rs-neutral-300)', paddingTop: '14px', display: 'flex', flexDirection: 'column', gap: '12px' }}>
                  <div>
                    <label style={{ display: 'block', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-700)', marginBottom: '6px' }}>Verified outcome</label>
                    <select
                      value={resolutionTargetState}
                      onChange={e => {
                        setResolutionTargetState(e.target.value as ResolveUnknownRefundTargetState);
                        setResolutionError(null);
                      }}
                      style={{ width: '100%', padding: '10px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', background: 'var(--rs-white)', color: 'var(--rs-neutral-900)' }}
                    >
                      <option value="Settled">Settled — refund was actually paid</option>
                      <option value="Failed">Failed — refund was not paid</option>
                    </select>
                  </div>

                  {resolutionTargetState === 'Settled' && (
                    <>
                      <div>
                        <label style={{ display: 'block', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-700)', marginBottom: '6px' }}>Refund method</label>
                        <select
                          value={resolutionRefundMode}
                          onChange={e => setResolutionRefundMode(e.target.value as RefundMode | '')}
                          style={{ width: '100%', padding: '10px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', background: 'var(--rs-white)', color: 'var(--rs-neutral-900)' }}
                        >
                          <option value="">Select method</option>
                          <option value="Cash">Cash</option>
                          <option value="UPI">UPI</option>
                          <option value="StoreCredit">Store Credit</option>
                        </select>
                      </div>

                      <div>
                        <label style={{ display: 'block', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-700)', marginBottom: '6px' }}>Confirmed refund amount</label>
                        <p style={{ margin: 0, fontWeight: 700, color: 'var(--rs-primary)' }}>{formatMoney(reservation.reservedAmount)}</p>
                        <p style={{ margin: '4px 0 0', fontSize: '11px', color: 'var(--rs-neutral-600)' }}>The original reserved amount is fixed and cannot be edited.</p>
                      </div>

                      {resolutionRefundMode === 'UPI' && (
                        <div>
                          <label style={{ display: 'block', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-700)', marginBottom: '6px' }}>UPI reference number *</label>
                          <input
                            value={resolutionReference}
                            onChange={e => setResolutionReference(e.target.value)}
                            maxLength={200}
                            placeholder="Enter the verified UPI reference"
                            style={{ width: '100%', boxSizing: 'border-box', padding: '10px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)' }}
                          />
                        </div>
                      )}
                    </>
                  )}

                  <div>
                    <label style={{ display: 'block', fontSize: '12px', fontWeight: 600, color: 'var(--rs-neutral-700)', marginBottom: '6px' }}>Resolution reason * (maximum 500 characters)</label>
                    <textarea
                      value={resolutionReason}
                      onChange={e => setResolutionReason(e.target.value)}
                      maxLength={500}
                      rows={3}
                      placeholder="Record what was checked and why this outcome is confirmed."
                      style={{ width: '100%', boxSizing: 'border-box', padding: '10px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', resize: 'vertical' }}
                    />
                  </div>

                  {resolutionError && (
                    <div role="alert" style={{ color: 'var(--rs-danger)', fontSize: '12px' }}>{resolutionError}</div>
                  )}

                  <button
                    type="button"
                    disabled={resolvingReservationId !== null || !resolutionReason.trim() || (resolutionTargetState === 'Settled' && (!resolutionRefundMode || (resolutionRefundMode === 'UPI' && !resolutionReference.trim())))}
                    onClick={() => handleResolveUnknownRefund(reservation.refundReservationId, reservation.reservedAmount)}
                    style={{ padding: '11px 14px', border: 'none', borderRadius: 'var(--rs-radius)', background: resolvingReservationId === reservation.refundReservationId ? 'var(--rs-neutral-300)' : 'var(--rs-primary)', color: 'var(--rs-white)', fontWeight: 600, cursor: resolvingReservationId !== null ? 'not-allowed' : 'pointer' }}
                  >
                    {resolvingReservationId === reservation.refundReservationId ? 'Resolving…' : `Confirm ${resolutionTargetState} outcome`}
                  </button>
                </div>
              )}
            </div>
          ))}
          {!canResolveUnknownRefund && (
            <p style={{ margin: 0, fontSize: '12px', color: 'var(--rs-neutral-700)' }}>A manager, the owner or a super admin must resolve these reservations.</p>
          )}
        </section>
      )}

      {/* C4: show the audit information recorded for resolved reservations */}
      {(detail.reservations ?? []).some(r => r.state === 'Settled' || r.state === 'Failed') && (
        <section style={{ ...cardStyle, padding: '16px' }}>
          <h2 style={{ margin: '0 0 12px', fontSize: '14px', color: 'var(--rs-neutral-900)' }}>Refund Resolution Audit</h2>
          {detail.reservations.filter(r => r.state === 'Settled' || r.state === 'Failed').map(reservation => (
            <div key={reservation.refundReservationId} style={{ padding: '10px 0', borderTop: '1px solid var(--rs-neutral-300)', fontSize: '12px', color: 'var(--rs-neutral-700)' }}>
              <p style={{ margin: 0, fontWeight: 700, color: reservation.state === 'Settled' ? 'var(--rs-success)' : 'var(--rs-danger)' }}>
                {reservation.state} · {formatMoney(reservation.reservedAmount)}
              </p>
              <p style={{ margin: '4px 0 0' }}>Resolved: {reservation.resolvedAt ? new Date(reservation.resolvedAt).toLocaleString('en-IN') : 'Timestamp unavailable'}</p>
              <p style={{ margin: '4px 0 0' }}>Reason: {reservation.resolutionReason || 'Not provided'}</p>
              {reservation.resolvedByUserId && <p style={{ margin: '4px 0 0' }}>Resolved by user ID: {reservation.resolvedByUserId}</p>}
            </div>
          ))}
        </section>
      )}

      {/* Inline refund recording for Pending/Approved returns */}
      {/* C4: C4 returns settle their Pending reservations; legacy returns (no
          reservations) keep the single whole-return refund. Exchanges are never
          refunded - their value went to the replacement item. */}
      {!detail.isExchange && (
        (detail.reservations ?? []).length > 0
          ? pendingReservedAmount(detail) > 0
          : (detail.status === 'Pending' || detail.status === 'Approved') && (detail.refunds ?? []).length === 0
      ) && (
        <div>
          {refundError && (
            <div style={{ marginBottom: '12px', background: 'var(--rs-danger-bg)', border: '1px solid var(--rs-danger)', borderRadius: 'var(--rs-radius)', padding: '10px 16px', fontSize: '13px', color: 'var(--rs-danger)' }}>
              {refundError}
            </div>
          )}
          <RefundModeCapture
            refundMode={refundMode}
            onRefundModeChange={setRefundMode}
            refundAmount={refundAmount}
            maxRefundAmount={(detail.reservations ?? []).length > 0 ? pendingReservedAmount(detail) : detail.totalRefundableAmount}
            amountLocked={(detail.reservations ?? []).length > 0}
            onRefundAmountChange={setRefundAmount}
            referenceNumber={refundRef}
            onReferenceNumberChange={setRefundRef}
            onSubmit={handleRecordRefund}
            submitting={refunding}
          />
        </div>
      )}

      {/* Return ledger */}
      <div style={{ ...cardStyle,  overflowX: 'auto'  }}>
        <div style={{ padding: '16px 24px', borderBottom: '1px solid var(--rs-neutral-300)' }}>
          <h2 style={{ fontSize: '15px', fontWeight: 600, color: 'var(--rs-neutral-900)', margin: 0 }}>Inventory Ledger Entries</h2>
          <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', margin: '2px 0 0 0' }}>Stock movements written by this return/exchange.</p>
        </div>
        {detail.ledgerEntries.length === 0 ? (
          <p style={{ padding: '24px', fontSize: '13px', color: 'var(--rs-neutral-600)' }}>No ledger entries found.</p>
        ) : (
          <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '14px' }}>
            <thead>
              <tr style={{ background: 'var(--rs-neutral-100)', borderBottom: '1px solid var(--rs-neutral-300)' }}>
                {['SKU', 'Type', 'Qty', 'Refund line', 'Timestamp'].map((h, i) => (
                  <th key={h} style={{ textAlign: i === 0 || i === 1 ? 'left' : 'right', padding: '12px 16px', fontWeight: 600, color: 'var(--rs-neutral-600)', fontSize: '12px', textTransform: 'uppercase' }}>{h}</th>
                ))}
              </tr>
            </thead>
            <tbody>
              {detail.ledgerEntries.map((e, index) => (
                <tr key={e.returnLedgerId} style={{ borderBottom: index < detail.ledgerEntries.length - 1 ? '1px solid var(--rs-neutral-300)' : 'none' }}>
                  <td style={{ padding: '12px 16px', fontFamily: 'monospace', fontSize: '12px', color: 'var(--rs-neutral-900)' }}>{e.sku}</td>
                  <td style={{ padding: '12px 16px' }}>
                    <span style={{
                      fontSize: '11px', fontWeight: 500, padding: '2px 10px', borderRadius: '12px',
                      background: e.movementType === 'SaleReturn' ? 'var(--rs-primary-tint)' : 'var(--rs-info-bg)',
                      color: e.movementType === 'SaleReturn' ? 'var(--rs-primary)' : 'var(--rs-info)',
                    }}>
                      {e.movementType}
                    </span>
                  </td>
                  <td style={{ padding: '12px 16px', textAlign: 'right', color: 'var(--rs-neutral-900)' }}>{e.quantity}</td>
                  <td style={{ padding: '12px 16px', textAlign: 'right', color: 'var(--rs-neutral-900)' }}>{formatMoney(Math.abs(e.lineRefundAmount))}</td>
                  <td style={{ padding: '12px 16px', textAlign: 'right', color: 'var(--rs-neutral-600)', fontSize: '12px' }}>
                    {new Date(e.occurredAt).toLocaleString('en-IN')}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>
    </div>
  );
}
