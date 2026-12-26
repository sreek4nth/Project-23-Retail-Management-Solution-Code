// src/pages/gst/GstInvoicePage.tsx
// Phase 7 — Module 7.3 + 7.4: View GST invoice for a completed sale.
// Accessible via /invoices/:saleId — linked from billing history.
// Shows full tax breakdown and Print / Reprint buttons.

import { useEffect, useState } from 'react';
import { useParams, useNavigate } from 'react-router-dom';
import { gstInvoiceService } from '../../services/gst/gstService';
import GstInvoiceView from '../../components/gst/GstInvoiceView.tsx';
import PrintHistoryPanel from '../../components/printing/PrintHistoryPanel.tsx';
import type { GstInvoiceSummary } from '../../types/gst';
import VoidSaleDialog from '../../components/billing/VoidSaleDialog';
import ShareInvoiceButtons from '../../components/printing/ShareInvoiceButtons';
import type { SaleVoidResponse } from '../../services/billing/saleVoidService';

export default function GstInvoicePage() {
  const { saleId } = useParams<{ saleId: string }>();
  const navigate = useNavigate();

  const [invoice, setInvoice] = useState<GstInvoiceSummary | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState('');
  // W6-5: the server answers "Sale not found." for a bill that does not exist or belongs to a shop this user
  // cannot see. Then there is nothing to void, so the Void button is not offered. Other failures (for example
  // "Invoice not generated") keep the button: voiding stays independent of the invoice view (C4 P0-B).
  const [saleNotVisible, setSaleNotVisible] = useState(false);
  const [showHistory, setShowHistory] = useState(false);
  // C4 P0-5: void flow.
  const [voidOpen, setVoidOpen] = useState(false);
  const [voidResult, setVoidResult] = useState<SaleVoidResponse | null>(null);

  useEffect(() => {
    if (!saleId) return;
    load();
  }, [saleId]);

  const load = async () => {
    setLoading(true);
    setError('');
    setSaleNotVisible(false);
    try {
      const data = await gstInvoiceService.getGstInvoice(saleId!);
      setInvoice(data);
    } catch (e) {
      const serverError = (e as { response?: { data?: { error?: unknown } } })?.response?.data?.error;
      if (serverError === 'Sale not found.') {
        setSaleNotVisible(true);
        setError('This bill was not found, or it belongs to a shop you cannot see.');
      } else {
        setError('Failed to load GST invoice. The sale may not exist or GST is not configured.');
      }
    } finally {
      setLoading(false);
    }
  };

  const handlePrint = () => {
    // Opens the dedicated print page in a new tab — no nav chrome
    window.open(`/receipts/${saleId}/print`, '_blank');
  };

  const handleReprint = () => {
    window.open(`/receipts/${saleId}/print?reprint=true`, '_blank');
  };

  return (
    <div style={{ padding: '32px', maxWidth: '800px' }}>
      {/* Breadcrumb */}
      <div style={{ display: 'flex', alignItems: 'center', gap: '8px', marginBottom: '20px', fontSize: '13px', color: '#6b7280' }}>
        <button
          onClick={() => navigate(-1)}
          style={{ background: 'none', border: 'none', color: '#4f46e5', cursor: 'pointer', fontSize: '13px', padding: 0 }}
        >
          ← Back
        </button>
        <span>/</span>
        <span>GST Invoice</span>
        {invoice && <span>/ {invoice.invoiceNumber}</span>}
      </div>

      {/* Page title */}
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '20px' }}>
        <h2 style={{ fontSize: '22px', fontWeight: 700, color: '#111827', margin: 0 }}>
          GST Invoice
        </h2>
        {invoice && (
          <div style={{ display: 'flex', gap: '8px' }}>
          {/* W2 slice 9: A4 tax invoice for print / PDF */}
          <button
            onClick={() => window.open(`/invoices/${saleId}/document`, '_blank')}
            style={{ padding: '7px 14px', background: 'white', border: '1px solid #d1d5db', borderRadius: '8px', fontSize: '13px', cursor: 'pointer', color: '#374151' }}
          >
            A4 invoice / PDF
          </button>
          <button
            onClick={() => setShowHistory(h => !h)}
            style={{
              padding: '7px 14px',
              background: 'white',
              border: '1px solid #d1d5db',
              borderRadius: '8px',
              fontSize: '13px',
              cursor: 'pointer',
              color: '#374151',
            }}
          >
            {showHistory ? 'Hide' : 'View'} Print History
          </button>
          </div>
        )}
      </div>

      {/* Loading */}
      {loading && (
        <div style={{ color: '#6b7280', fontSize: '14px', padding: '40px 0', textAlign: 'center' }}>
          Loading GST invoice…
        </div>
      )}

      {/* Error */}
      {error && !loading && (
        <div style={{
          background: '#fef2f2',
          border: '1px solid #fecaca',
          borderRadius: '12px',
          padding: '20px',
          color: '#dc2626',
          fontSize: '14px',
        }}>
          {error}
        </div>
      )}

      {/* C4 P0-B: void action is independent of GST invoice retrieval. */}
      {saleId && !loading && !saleNotVisible && !invoice?.cancelledAt && !voidResult && (
        <div style={{ marginBottom: '16px', display: 'flex', justifyContent: 'flex-end' }}>
          <button
            onClick={() => setVoidOpen(true)}
            style={{ padding: '7px 14px', background: 'white', border: '1px solid #dc2626', color: '#dc2626', borderRadius: '8px', fontSize: '13px', cursor: 'pointer' }}
          >
            Void sale…
          </button>
        </div>
      )}

      {voidOpen && saleId && (
        <VoidSaleDialog
          saleId={saleId}
          invoiceNumber={invoice?.invoiceNumber}
          grandTotal={invoice?.grandTotal}
          onCancel={() => setVoidOpen(false)}
          onVoided={(r) => { setVoidOpen(false); setVoidResult(r); void load(); }}
        />
      )}

      {voidResult && (
        <div role="status" style={{ marginBottom: '16px', padding: '12px 16px', borderRadius: '10px', border: '1px solid #bbf7d0', background: '#f0fdf4', color: '#166534', fontSize: '14px' }}>
          <strong>Sale voided successfully.</strong>
          <div style={{ marginTop: '6px' }}>
            Hand back: cash ₹{voidResult.cashReturned.toFixed(2)}
            {voidResult.nonCashReturned > 0 && <> · UPI/card ₹{voidResult.nonCashReturned.toFixed(2)} (refund outside the till)</>}
            {voidResult.storeCreditReissued > 0 && <> · store credit ₹{voidResult.storeCreditReissued.toFixed(2)} re-issued</>}
            {voidResult.creditReversed > 0 && <> · credit ₹{voidResult.creditReversed.toFixed(2)} reversed</>}
          </div>
        </div>
      )}

      {/* GST Invoice */}
      {invoice && !loading && (
        <>
          {invoice.cancelledAt && (
            <div role="status" style={{ marginBottom: '16px', padding: '12px 16px', borderRadius: '10px', border: '1px solid #fecaca', background: '#fef2f2', color: '#991b1b', fontSize: '14px' }}>
              <strong>VOID — invoice cancelled</strong> on {new Date(invoice.cancelledAt).toLocaleString()}. This sale is excluded from sales, tax and cash totals.
            </div>
          )}
          {/* W5 slice 3: manual share (the user sends it; nothing is sent by the system) */}
          {saleId && <ShareInvoiceButtons saleId={saleId} />}
          {/* Print history panel */}
          {showHistory && saleId && (
            <div style={{ marginBottom: '20px' }}>
              <PrintHistoryPanel saleId={saleId} />
            </div>
          )}

          {/* Invoice card */}
          <div style={{
            background: 'white',
            borderRadius: '12px',
            border: '1px solid #e5e7eb',
            padding: '28px',
          }}>
            <GstInvoiceView
              invoice={invoice}
              onPrint={handlePrint}
              onReprint={handleReprint}
            />
          </div>
        </>
      )}
    </div>
  );
}