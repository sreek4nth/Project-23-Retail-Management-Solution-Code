// src/pages/receipts/ReceiptPrintPage.tsx
// Phase 7 — Module 7.4: Dedicated print route for thermal receipts.
// Mounted at /receipts/:saleId/print — renders with NO sidebar/topbar chrome.
// Calls printInvoice or reprintInvoice API, then triggers window.print().
// The ?reprint=true query param switches to reprint mode.

import { useEffect, useRef, useState } from 'react';
import { useParams, useSearchParams } from 'react-router-dom';
import { printService } from '../../services/gst/gstService';
import ThermalReceipt from '../../components/printing/ThermalReceipt.tsx';
import type { PrintInvoiceResponse } from '../../types/gst';

export default function ReceiptPrintPage() {
  const { saleId } = useParams<{ saleId: string }>();
  const [searchParams] = useSearchParams();
  const isReprint = searchParams.get('reprint') === 'true';

  const [result, setResult] = useState<PrintInvoiceResponse | null>(null);
  const [error, setError] = useState('');
  const [loading, setLoading] = useState(true);
  const hasPrinted = useRef(false);

  useEffect(() => {
    if (!saleId) return;
    load();
  }, [saleId]);

  const load = async () => {
    setLoading(true);
    try {
      const data = isReprint
        ? await printService.reprintInvoice(saleId!)
        : await printService.printInvoice(saleId!);
      setResult(data);
    } catch {
      setError('Failed to load invoice for printing. Please close and try again.');
    } finally {
      setLoading(false);
    }
  };

  // Auto-trigger print dialog once data is loaded (only once per mount)
  useEffect(() => {
    if (result && !hasPrinted.current) {
      hasPrinted.current = true;
      // Small delay so the receipt renders fully before the dialog opens
      const timer = setTimeout(() => window.print(), 350);
      return () => clearTimeout(timer);
    }
  }, [result]);

  if (loading) {
    return (
      <div style={centerStyle}>
        <p style={{ color: '#6b7280', fontSize: '14px' }}>Preparing receipt…</p>
      </div>
    );
  }

  if (error) {
    return (
      <div style={centerStyle}>
        <p style={{ color: '#dc2626', fontSize: '14px' }}>{error}</p>
        <button onClick={() => window.close()} style={closeBtn}>Close</button>
      </div>
    );
  }

  if (!result) return null;

  return (
    <div>
      {/* Screen-only controls — hidden during print via CSS */}
      <div className="no-print" style={{
        background: '#f9fafb',
        borderBottom: '1px solid #e5e7eb',
        padding: '10px 16px',
        display: 'flex',
        gap: '10px',
        alignItems: 'center',
      }}>
        <span style={{ fontSize: '13px', color: '#374151', fontWeight: 500 }}>
          {isReprint ? '🔄 Reprint' : '🖨️ Print'} — Invoice {result.invoice.invoiceNumber}
        </span>
        <button onClick={() => window.print()} style={printBtn}>Print Now</button>
        <button onClick={() => window.close()} style={closeBtn}>Close</button>
      </div>

      {/* The receipt — this is what gets printed */}
      <div style={{ padding: '12px 0' }}>
        <ThermalReceipt
          invoice={result.invoice}
          printType={result.printType}
        />
      </div>
    </div>
  );
}

const centerStyle: React.CSSProperties = {
  display: 'flex',
  flexDirection: 'column',
  alignItems: 'center',
  justifyContent: 'center',
  height: '100vh',
  gap: '12px',
};

const printBtn: React.CSSProperties = {
  padding: '6px 14px',
  background: '#4f46e5',
  color: 'white',
  border: 'none',
  borderRadius: '6px',
  fontSize: '13px',
  cursor: 'pointer',
};

const closeBtn: React.CSSProperties = {
  padding: '6px 14px',
  background: 'white',
  color: '#374151',
  border: '1px solid #d1d5db',
  borderRadius: '6px',
  fontSize: '13px',
  cursor: 'pointer',
};