// src/pages/returns/ProcessReturnPage.tsx
// Phase 5 — Step-by-step return flow: load invoice → select items → confirm.
// Phase 7 fix: navigate() called before onClose() to preserve location.state.
// Phase 10 UI/UX: rewritten from non-functional Tailwind classes to real inline
// styles using design tokens. Removed leftover debug console.log statements.
// All logic, routes, and data behaviour unchanged.

import ReturnDeliveryChooser, { type ReturnDeliveryChoice } from '../../components/returns/ReturnDeliveryChooser';
import { useState, useEffect, useRef } from 'react';
import { useNavigate, useLocation } from 'react-router-dom';
import InvoiceSearchWidget from '../../components/returns/InvoiceSearchWidget';
import ReturnItemSelector  from '../../components/returns/ReturnItemSelector';
import ReturnSummaryPanel  from '../../components/returns/ReturnSummaryPanel';
import { returnsService }  from '../../services/returns/returnsService';
import { getApiError } from '../../api/apiError';
import type { ReturnableItemsResponse, ReturnItemInput, ReturnQuote } from '../../types/returns';

export default function ProcessReturnPage() {
  const navigate  = useNavigate();
  const location  = useLocation();
  const loadedRef = useRef(false);

  const preloaded = (location.state as { saleData?: ReturnableItemsResponse } | null)?.saleData;
  const preloadedSaleId = (location.state as { saleId?: string } | null)?.saleId ?? null;

  const [saleData, setSaleData]         = useState<ReturnableItemsResponse | null>(preloaded ?? null);
  const [selected, setSelected]         = useState<ReturnItemInput[]>([]);
  const [returnReason, setReturnReason] = useState('');
  const [deliveryChoice, setDeliveryChoice] = useState<ReturnDeliveryChoice>({});   // W4 slice 7
  const [notes, setNotes]               = useState('');
  const [submitting, setSubmitting]     = useState(false);
  const [error, setError]               = useState<string | null>(null);

  // C4: exact server-computed refund for the current selection.
  const [quote, setQuote]               = useState<ReturnQuote | null>(null);
  // C4 P0-5: manager approval when a cashier's refund exceeds the return limit.
  const [approvalNeeded, setApprovalNeeded] = useState(false);
  const [managerEmail, setManagerEmail]     = useState('');
  const [managerPin, setManagerPin]         = useState('');

  useEffect(() => {
    if (preloadedSaleId && !saleData && !loadedRef.current) {
      loadedRef.current = true;
      window.history.replaceState({}, document.title);

      returnsService
        .getReturnableItems(preloadedSaleId)
        .then(data => setSaleData(data))
        .catch(() => setError('Could not load sale items. Please try again.'));
    }
  }, [preloadedSaleId]);

  useEffect(() => {
    setQuote(null);
    setApprovalNeeded(false);
    if (!saleData || selected.length === 0) return;
    let cancelled = false;
    const timer = window.setTimeout(() => {
      returnsService
        .getReturnQuote(saleData.saleId, selected)
        .then(q => { if (!cancelled) { setQuote(q); setApprovalNeeded(q.approvalRequired); } })
        .catch(err => { if (!cancelled) setError(getApiError(err, 'Could not calculate the refund.').message); });
    }, 250);
    return () => { cancelled = true; window.clearTimeout(timer); };
  }, [saleData, selected]);

  const handleSaleLoaded = (data: ReturnableItemsResponse) => {
    setSaleData(data);
    setSelected([]);
    setReturnReason('');
    setNotes('');
    setError(null);
  };

  const handleSubmit = async () => {
    if (!saleData || selected.length === 0 || !returnReason.trim()) return;
    setSubmitting(true);
    setError(null);
    try {
      // C4 P0-5: when approval is needed, the manager's PIN is verified first and the
      // resulting single-use token (bound to these exact lines and the server total)
      // is sent with the return. The server re-checks everything.
      let returnApprovalTokenId: string | undefined;
      if (approvalNeeded) {
        if (!managerEmail.trim() || !managerPin.trim()) {
          setError('Manager email and PIN are required to approve this return.');
          setSubmitting(false);
          return;
        }
        const token = await returnsService.requestReturnApprovalToken({
          managerEmail: managerEmail.trim(),
          pin: managerPin.trim(),
          originalSaleId: saleData.saleId,
          items: selected,
        });
        returnApprovalTokenId = token.approvalTokenId;
      }
      const result = await returnsService.processReturn({
        originalSaleId: saleData.saleId,
        items: selected,
        returnReason: returnReason.trim(),
        notes: notes.trim() || undefined,
        returnApprovalTokenId,
        ...deliveryChoice,
      });
      navigate(`/returns/${result.saleReturnId}`, { state: { justCreated: true } });
    } catch (err: unknown) {
      const info = getApiError(err, 'Return processing failed. Please try again.');
      if (info.code === 'return_approval_required') setApprovalNeeded(true);
      setManagerPin('');
      setError(info.message);
      setSubmitting(false);
    }
  };

  return (
    <div style={{ maxWidth: '1100px', margin: '0 auto', padding: '32px 16px', display: 'flex', flexDirection: 'column', gap: '24px' }}>
      {/* Header */}
      <div style={{ display: 'flex', alignItems: 'center', gap: '12px' }}>
        <button onClick={() => navigate('/returns')} style={{ background: 'none', border: 'none', color: 'var(--rs-neutral-600)', cursor: 'pointer', fontSize: '14px', padding: 0 }}>
          ← Back
        </button>
        <h1 style={{ fontSize: '20px', fontWeight: 700, color: 'var(--rs-neutral-900)', margin: 0 }}>Process Return</h1>
      </div>

      {error && (
        <div style={{ background: 'var(--rs-danger-bg)', border: '1px solid var(--rs-danger)', borderRadius: 'var(--rs-radius)', padding: '12px 16px', fontSize: '13px', color: 'var(--rs-danger)' }}>
          {error}
        </div>
      )}

      {saleData && approvalNeeded && (
        <div role="region" aria-label="Manager approval" style={{ background: 'var(--rs-warning-bg)', border: '1px solid var(--rs-warning)', borderRadius: 'var(--rs-radius)', padding: '16px', display: 'flex', flexDirection: 'column', gap: '10px', fontSize: '13px' }}>
          <strong style={{ color: 'var(--rs-neutral-900)' }}>Manager approval required</strong>
          <span style={{ color: 'var(--rs-neutral-900)' }}>
            This refund{quote ? ` of ₹${quote.totalRefundable.toLocaleString('en-IN', { minimumFractionDigits: 2 })}` : ''} is above
            the cashier limit{quote ? ` of ₹${quote.cashierReturnApprovalLimit.toLocaleString('en-IN', { minimumFractionDigits: 2 })}` : ''}.
            A manager must enter their email and PIN. The approval is valid for 60 seconds and only for these items.
          </span>
          <div style={{ display: 'flex', gap: '12px', flexWrap: 'wrap' }}>
            <label style={{ display: 'flex', flexDirection: 'column', gap: '4px', fontWeight: 600, color: 'var(--rs-neutral-600)' }}>
              Manager email
              <input type="email" autoComplete="off" value={managerEmail} onChange={e => setManagerEmail(e.target.value)}
                style={{ padding: '8px 10px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', minWidth: '240px' }} />
            </label>
            <label style={{ display: 'flex', flexDirection: 'column', gap: '4px', fontWeight: 600, color: 'var(--rs-neutral-600)' }}>
              Manager PIN
              <input type="password" inputMode="numeric" autoComplete="off" maxLength={6} value={managerPin} onChange={e => setManagerPin(e.target.value)}
                style={{ padding: '8px 10px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', width: '120px' }} />
            </label>
          </div>
        </div>
      )}

      {!saleData && !preloadedSaleId && (
        <InvoiceSearchWidget onSaleLoaded={handleSaleLoaded} />
      )}

      {!saleData && preloadedSaleId && !error && (
        <div style={{ background: 'var(--rs-white)', borderRadius: 'var(--rs-radius)', border: '1px solid var(--rs-neutral-300)', padding: '32px', textAlign: 'center', fontSize: '13px', color: 'var(--rs-neutral-600)' }}>
          Loading invoice items…
        </div>
      )}

      {saleData && (
        <>
          {/* Invoice context bar */}
          <div style={{
            background: 'var(--rs-primary-tint)', border: '1px solid var(--rs-primary)', borderRadius: 'var(--rs-radius)',
            padding: '12px 16px', display: 'flex', alignItems: 'center', justifyContent: 'space-between', fontSize: '13px',
          }}>
            <span style={{ color: 'var(--rs-primary)', fontWeight: 500 }}>
              Invoice {saleData.invoiceNumber || saleData.saleId.slice(0, 8) + '…'}
              {saleData.customerName && (
                <span style={{ color: 'var(--rs-primary)', opacity: 0.8, marginLeft: '8px' }}>— {saleData.customerName}</span>
              )}
            </span>
            <button
              onClick={() => { setSaleData(null); loadedRef.current = false; }}
              style={{ fontSize: '12px', color: 'var(--rs-primary)', background: 'none', border: 'none', textDecoration: 'underline', cursor: 'pointer' }}
            >
              Change invoice
            </button>
          </div>

          <ReturnDeliveryChooser saleId={saleData.saleId} value={deliveryChoice} onChange={setDeliveryChoice} />

          <div style={{ display: 'grid', gridTemplateColumns: '2fr 1fr', gap: '24px' }}>
            {/* Left: item selector */}
            <div>
              <ReturnItemSelector
                items={saleData.items}
                selected={selected}
                onChange={setSelected}
                quote={quote}
                showDisposition
              />
            </div>

            {/* Right: summary + submit */}
            <div>
              <ReturnSummaryPanel
                invoiceNumber={saleData.invoiceNumber}
                saleDate={saleData.saleDate}
                customerName={saleData.customerName}
                originalTotal={saleData.originalTotal}
                items={saleData.items}
                selected={selected}
                returnReason={returnReason}
                onReasonChange={setReturnReason}
                notes={notes}
                onNotesChange={setNotes}
                onSubmit={handleSubmit}
                submitting={submitting}
                quote={quote}
                submitLabel={approvalNeeded ? 'Approve & Process Return' : 'Process Return'}
              />
            </div>
          </div>
        </>
      )}
    </div>
  );
}