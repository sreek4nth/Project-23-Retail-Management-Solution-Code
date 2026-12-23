// src/pages/returns/ProcessExchangePage.tsx
// Phase 5 — Exchange flow: return items + pick replacement + settle the difference.
// ADR 007 (C4 P0-D): Exchange = Return + new sale. The server is authoritative for
// R (return value) and G (replacement grand total, tax included); this page shows a
// live preview (R from the real /returns/quote endpoint, G computed client-side via
// calculateSale(), the same GST-inclusive pipeline the server's SaleCalculator uses)
// and lets the cashier capture whatever settlement ADR 007 requires:
//   - G > R: extra tenders (Cash/UPI/Card) for the difference, via PaymentCapturePanel.
//   - R > G: how the leftover credit is paid out (Cash/UPI/StoreCredit).
//   - R = G: nothing extra — straight credit, no cash moves.
// The final numbers are always recomputed and enforced server-side; this client-side
// G already mirrors the server's GST/rounding rules exactly (A03 GST-reconciliation
// fix, 2026-12-03), so in the normal case the preview and the server agree to the
// cent. A reconciliation error can still surface on submit for other reasons (price
// changed between preview and submit, etc.), in which case the cashier adjusts the
// tender and retries.

import { useState, useEffect } from 'react';
import { useNavigate, useLocation } from 'react-router-dom';
import InvoiceSearchWidget    from '../../components/returns/InvoiceSearchWidget';
import ReturnItemSelector     from '../../components/returns/ReturnItemSelector';
import ReturnSummaryPanel     from '../../components/returns/ReturnSummaryPanel';
import ExchangeProductPicker  from '../../components/returns/ExchangeProductPicker';
import PaymentCapturePanel    from '../../components/billing/PaymentCapturePanel';
import { getReconciliationError } from '../../services/billing/paymentValidator';
import { calculateSale }      from '../../services/billing/saleCalculator';
import { returnsService }     from '../../services/returns/returnsService';
import type {
  ReturnableItemsResponse, ReturnItemInput, ReturnQuote, RefundMode, ExchangePaymentInput,
} from '../../types/returns';
import type { PaymentSplitEntry } from '../../types/billing';

interface SelectedVariant {
  productVariantId: string;
  productName: string;
  sku: string;
  sellingPrice: number;
  // A03 GST-reconciliation fix: needed so the replacement total can be priced
  // GST-inclusive via calculateSale(), matching the backend's SaleCalculator.
  gstRate: number;
  isTaxInclusive: boolean;
}

function formatMoney(n: number) {
  return `₹${n.toLocaleString('en-IN', { minimumFractionDigits: 2 })}`;
}

function round2(n: number) {
  return Math.round(n * 100) / 100;
}

// A03 GST-reconciliation fix: extracted as a pure, exported function so the
// replacement-pricing logic can be unit-tested directly (see
// ProcessExchangePage.test.tsx), matching this project's established
// no-RTL / extracted-logic test convention (e.g. scannerService.scanToCart).
export interface ReplacementLineInput {
  productVariantId: string;
  sellingPrice: number;
  gstRate: number;
  isTaxInclusive: boolean;
}

export function computeExchangeTotals(
  replacement: ReplacementLineInput | null,
  replacementQty: number,
  returnValue: number
): { replacementEstimate: number; difference: number } {
  // GST-inclusive estimate (A03 fix, 2026-12-03): calculateSale() mirrors the backend's
  // SaleCalculator.CalculateSale exactly, so this already matches the server's G for the
  // single-line, no-discount exchange replacement case to the cent. A mismatch would still
  // surface as a clear reconciliation error on submit rather than silently moving the wrong
  // amount of money.
  const replacementEstimate = replacement
    ? calculateSale([{
        productVariantId: replacement.productVariantId,
        quantity: replacementQty,
        unitPrice: replacement.sellingPrice,
        gstRate: replacement.gstRate,
        taxInclusive: replacement.isTaxInclusive,
      }]).grandTotal
    : 0;
  const difference = round2(replacementEstimate - returnValue);
  return { replacementEstimate, difference };
}

let nextSplitId = 1;

export default function ProcessExchangePage() {
  const navigate = useNavigate();
  const location = useLocation();
  const preloaded = (location.state as { saleData?: ReturnableItemsResponse } | null)?.saleData;

  const [saleData, setSaleData]             = useState<ReturnableItemsResponse | null>(preloaded ?? null);
  const [selected, setSelected]             = useState<ReturnItemInput[]>([]);
  const [returnReason, setReturnReason]     = useState('');
  const [notes, setNotes]                   = useState('');
  const [replacement, setReplacement]       = useState<SelectedVariant | null>(null);
  const [replacementQty, setReplacementQty] = useState(1);
  const [submitting, setSubmitting]         = useState(false);
  const [error, setError]                   = useState<string | null>(null);

  // ADR 007: R, authoritatively priced via the same /returns/quote endpoint ProcessReturn
  // uses. This is the exact amount the exchange handler will use server-side for R.
  const [quote, setQuote]           = useState<ReturnQuote | null>(null);
  const [quoteLoading, setQuoteLoading] = useState(false);
  const [quoteError, setQuoteError]     = useState<string | null>(null);

  useEffect(() => {
    if (!saleData || selected.length === 0) {
      setQuote(null);
      setQuoteError(null);
      return;
    }
    let cancelled = false;
    setQuoteLoading(true);
    returnsService.getReturnQuote(saleData.saleId, selected)
      .then(q => {
        if (cancelled) return;
        setQuote(q);
        setQuoteError(null);
      })
      .catch((err: unknown) => {
        if (cancelled) return;
        setQuote(null);
        setQuoteError(err instanceof Error ? err.message : 'Could not price this return.');
      })
      .finally(() => { if (!cancelled) setQuoteLoading(false); });
    return () => { cancelled = true; };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [saleData, JSON.stringify(selected)]);

  // W5.1-0c (F-47): goods from a bill still owed on first lower those dues; only the money really received
  // for them can pay for the replacement or be paid back.
  const duesLowered = quote?.duesLowered ?? 0;
  const returnValue = quote ? (quote.moneyRefundable ?? quote.totalRefundable) : 0;

  const { replacementEstimate, difference } = computeExchangeTotals(replacement, replacementQty, returnValue);

  // ── Settlement: G > R — extra tenders for the difference ──────────────────────
  const [extraPayments, setExtraPayments] = useState<PaymentSplitEntry[]>([]);

  useEffect(() => {
    if (difference > 0.01 && quote) {
      const amount = difference;
      setExtraPayments([{
        id: String(nextSplitId++),
        paymentMode: 'Cash',
        amount,
        cashReceived: amount,
        cashApplied: amount,
        changeGiven: 0,
      }]);
    } else {
      setExtraPayments([]);
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [difference > 0.01, quote != null]);

  // ── Settlement: R > G — how the leftover gets paid out ─────────────────────────
  const [leftoverMode, setLeftoverMode]           = useState<RefundMode>('Cash');
  const [leftoverReference, setLeftoverReference] = useState('');

  const needsExtraPayment = difference > 0.01 && !!quote;
  const needsLeftoverChoice = difference < -0.01 && !!quote;

  const extraPaymentError = needsExtraPayment
    ? getReconciliationError(difference, extraPayments)
    : null;

  const handleSubmit = async () => {
    if (!saleData || !replacement || selected.length === 0 || !returnReason.trim() || !quote) return;
    if (needsExtraPayment && extraPaymentError) {
      setError(extraPaymentError);
      return;
    }
    if (needsLeftoverChoice && leftoverMode === 'UPI' && !leftoverReference.trim()) {
      setError('A reference number is required for a UPI refund.');
      return;
    }

    setSubmitting(true);
    setError(null);
    try {
      const payments: ExchangePaymentInput[] | undefined = needsExtraPayment
        ? extraPayments.map(p => ({
            paymentMode: p.paymentMode as 'Cash' | 'UPI' | 'Card',
            amount: p.amount,
            referenceNumber: p.referenceNumber,
            cashReceived: p.cashReceived,
            cashApplied: p.cashApplied,
            changeGiven: p.changeGiven,
            operator: p.operator,
          }))
        : undefined;

      const result = await returnsService.processExchange({
        originalSaleId: saleData.saleId,
        returnItems: selected,
        replacementProductVariantId: replacement.productVariantId,
        replacementQuantity: replacementQty,
        returnReason: returnReason.trim(),
        notes: notes.trim() || undefined,
        payments,
        leftoverRefundMode: needsLeftoverChoice ? leftoverMode : undefined,
        leftoverReferenceNumber: needsLeftoverChoice && leftoverMode === 'UPI' ? leftoverReference.trim() : undefined,
      });
      navigate(`/returns/${result.saleReturnId}`, { state: { justCreated: true } });
    } catch (err: unknown) {
      const msg = err instanceof Error ? err.message : 'Exchange processing failed. Please try again.';
      setError(msg);
      setSubmitting(false);
    }
  };

  const canSubmit =
    saleData && replacement && selected.length > 0 && returnReason.trim().length > 0
    && !submitting && !!quote && !quoteLoading
    && !(needsExtraPayment && !!extraPaymentError)
    && !(needsLeftoverChoice && leftoverMode === 'UPI' && !leftoverReference.trim());

  // Difference banner color: orange = customer pays, green = store owes, gray = even
  const diffStyle =
    difference > 0.01
      ? { bg: 'var(--rs-warning-bg)', border: 'var(--rs-warning)', text: 'var(--rs-warning)' }
      : difference < -0.01
      ? { bg: 'var(--rs-success-bg)', border: 'var(--rs-success)', text: 'var(--rs-success)' }
      : { bg: 'var(--rs-neutral-100)', border: 'var(--rs-neutral-300)', text: 'var(--rs-neutral-900)' };

  return (
    <div style={{ maxWidth: '1100px', margin: '0 auto', padding: '32px 16px', display: 'flex', flexDirection: 'column', gap: '24px' }}>
      <div style={{ display: 'flex', alignItems: 'center', gap: '12px' }}>
        <button onClick={() => navigate('/returns')} style={{ background: 'none', border: 'none', color: 'var(--rs-neutral-600)', cursor: 'pointer', fontSize: '14px', padding: 0 }}>← Back</button>
        <h1 style={{ fontSize: '20px', fontWeight: 700, color: 'var(--rs-neutral-900)', margin: 0 }}>Process Exchange</h1>
      </div>

      {error && (
        <div style={{ background: 'var(--rs-danger-bg)', border: '1px solid var(--rs-danger)', borderRadius: 'var(--rs-radius)', padding: '12px 16px', fontSize: '13px', color: 'var(--rs-danger)' }}>{error}</div>
      )}

      {!saleData && <InvoiceSearchWidget onSaleLoaded={data => { setSaleData(data); setSelected([]); }} />}

      {saleData && (
        <>
          <div style={{ background: 'var(--rs-info-bg)', border: '1px solid var(--rs-info)', borderRadius: 'var(--rs-radius)', padding: '12px 16px', display: 'flex', alignItems: 'center', justifyContent: 'space-between', fontSize: '13px' }}>
            <span style={{ color: 'var(--rs-info)', fontWeight: 500 }}>
              Invoice {saleData.invoiceNumber || saleData.saleId.slice(0, 8) + '…'}
              {saleData.customerName && <span style={{ opacity: 0.8, marginLeft: '8px' }}>— {saleData.customerName}</span>}
            </span>
            <button onClick={() => setSaleData(null)} style={{ fontSize: '12px', color: 'var(--rs-info)', background: 'none', border: 'none', textDecoration: 'underline', cursor: 'pointer' }}>
              Change invoice
            </button>
          </div>

          <div style={{ display: 'grid', gridTemplateColumns: '2fr 1fr', gap: '24px' }}>
            <div style={{ display: 'flex', flexDirection: 'column', gap: '20px' }}>
              {/* Step 1: Items to return */}
              <ReturnItemSelector items={saleData.items} selected={selected} onChange={setSelected} />

              {quoteError && (
                <div style={{ fontSize: '12px', color: 'var(--rs-danger)' }}>{quoteError}</div>
              )}
              {quote?.approvalRequired && (
                <div style={{ background: 'var(--rs-warning-bg)', border: '1px solid var(--rs-warning)', borderRadius: 'var(--rs-radius)', padding: '10px 14px', fontSize: '13px', color: 'var(--rs-warning)' }}>
                  This return ({formatMoney(quote.totalRefundable)}) is above your cashier approval
                  limit ({formatMoney(quote.cashierReturnApprovalLimit)}). A manager will need to
                  approve it before this exchange can be submitted.
                </div>
              )}

              {/* Step 2: Replacement item */}
              <ExchangeProductPicker
                selectedVariantId={replacement?.productVariantId ?? ''}
                selectedVariantSku={replacement?.sku ?? ''}
                selectedVariantName={replacement?.productName ?? ''}
                selectedVariantPrice={replacement?.sellingPrice ?? 0}
                selectedVariantGstRate={replacement?.gstRate ?? 0}
                selectedVariantIsTaxInclusive={replacement?.isTaxInclusive ?? false}
                onVariantSelected={v => setReplacement(v.productVariantId ? v : null)}
                replacementQuantity={replacementQty}
                onQuantityChange={setReplacementQty}
              />

              {/* Difference summary */}
              {replacement && selected.length > 0 && (
                <div style={{ borderRadius: 'var(--rs-radius)', border: `1px solid ${diffStyle.border}`, background: diffStyle.bg, padding: '16px 20px' }}>
                  <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: '13px', marginBottom: '4px' }}>
                    <span style={{ color: 'var(--rs-neutral-600)' }}>
                      Items being returned {quoteLoading && '(pricing…)'}
                    </span>
                    <span style={{ fontWeight: 500, color: 'var(--rs-neutral-900)' }}>{formatMoney(quote?.totalRefundable ?? 0)}</span>
                  </div>
                  {duesLowered > 0 && (
                    <div data-testid="exchange-dues-lowered" style={{ display: 'flex', justifyContent: 'space-between', fontSize: '13px', marginBottom: '4px' }}>
                      <span style={{ color: 'var(--rs-neutral-600)' }}>Lowers the dues still owed on this bill (not money back)</span>
                      <span style={{ fontWeight: 500, color: 'var(--rs-neutral-900)' }}>−{formatMoney(duesLowered)}</span>
                    </div>
                  )}
                  <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: '13px', marginBottom: '8px' }}>
                    <span style={{ color: 'var(--rs-neutral-600)' }}>Replacement item ({replacementQty}×, incl. GST)</span>
                    <span style={{ fontWeight: 500, color: 'var(--rs-neutral-900)' }}>{formatMoney(replacementEstimate)}</span>
                  </div>
                  <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: '16px', fontWeight: 700, borderTop: `1px solid ${diffStyle.border}`, paddingTop: '8px' }}>
                    <span style={{ color: diffStyle.text }}>{difference > 0.01 ? 'Customer pays extra' : difference < -0.01 ? 'Store owes customer' : 'Even exchange'}</span>
                    <span style={{ color: diffStyle.text }}>
                      {Math.abs(difference) > 0.01 ? formatMoney(Math.abs(difference)) : '—'}
                    </span>
                  </div>
                  <p style={{ fontSize: '11px', color: 'var(--rs-neutral-600)', marginTop: '8px', marginBottom: 0 }}>
                    The replacement total shown already includes GST and mirrors the server's
                    calculation; the server still recomputes it exactly at submission.
                  </p>
                </div>
              )}

              {/* Step 3: Settlement — only once R is priced and a difference is showing */}
              {needsExtraPayment && (
                <div style={{ display: 'flex', flexDirection: 'column', gap: '8px' }}>
                  <h3 style={{ fontSize: '14px', fontWeight: 600, color: 'var(--rs-neutral-900)', margin: 0 }}>
                    Collect the difference
                  </h3>
                  <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', margin: '0 0 4px' }}>
                    The replacement costs more than the return. Capture how the customer is
                    paying the difference — the exact amount is confirmed when you submit.
                  </p>
                  <PaymentCapturePanel
                    grandTotal={difference}
                    splits={extraPayments}
                    onChange={setExtraPayments}
                  />
                  {extraPaymentError && (
                    <p style={{ fontSize: '12px', color: 'var(--rs-danger)', margin: 0 }}>{extraPaymentError}</p>
                  )}
                </div>
              )}

              {needsLeftoverChoice && (
                <div style={{ display: 'flex', flexDirection: 'column', gap: '8px' }}>
                  <h3 style={{ fontSize: '14px', fontWeight: 600, color: 'var(--rs-neutral-900)', margin: 0 }}>
                    Pay out the leftover
                  </h3>
                  <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', margin: '0 0 4px' }}>
                    The return is worth more than the replacement. Choose how to give the
                    customer the leftover credit.
                  </p>
                  <div style={{ display: 'flex', gap: '8px', alignItems: 'center', flexWrap: 'wrap' }}>
                    {(['Cash', 'UPI', 'StoreCredit'] as RefundMode[]).map(mode => (
                      <button
                        key={mode}
                        onClick={() => setLeftoverMode(mode)}
                        style={{
                          padding: '6px 14px',
                          borderRadius: 'var(--rs-radius)',
                          border: `1px solid ${leftoverMode === mode ? 'var(--rs-primary)' : 'var(--rs-neutral-300)'}`,
                          background: leftoverMode === mode ? 'var(--rs-primary)' : 'var(--rs-white)',
                          color: leftoverMode === mode ? 'var(--rs-white)' : 'var(--rs-neutral-900)',
                          fontSize: '13px',
                          cursor: 'pointer',
                        }}
                      >
                        {mode === 'StoreCredit' ? 'Store Credit' : mode}
                      </button>
                    ))}
                    {leftoverMode === 'UPI' && (
                      <input
                        type="text"
                        placeholder="UPI reference no."
                        value={leftoverReference}
                        onChange={e => setLeftoverReference(e.target.value)}
                        style={{ fontSize: '13px', padding: '6px 8px', borderRadius: 'var(--rs-radius)', border: '1px solid var(--rs-neutral-300)', flex: 1, minWidth: '140px' }}
                      />
                    )}
                  </div>
                </div>
              )}
            </div>

            {/* Right: reason + submit */}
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
                submitLabel="Process Exchange"
              />
              {!canSubmit && replacement === null && selected.length > 0 && (
                <p style={{ fontSize: '12px', color: 'var(--rs-warning)', marginTop: '8px', textAlign: 'center' }}>
                  Select a replacement item to continue.
                </p>
              )}
              {!canSubmit && replacement !== null && quoteLoading && (
                <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', marginTop: '8px', textAlign: 'center' }}>
                  Pricing the return…
                </p>
              )}
            </div>
          </div>
        </>
      )}
    </div>
  );
}
