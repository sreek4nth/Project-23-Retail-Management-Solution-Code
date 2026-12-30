// src/pages/receipts/ReceiptPrintPage.tsx
// Phase 7 — Module 7.4: Dedicated print route for thermal receipts (/receipts/:saleId/print, no menu chrome).
// W5 slice 3 (W5-03): opening the page records nothing. It shows the posted invoice and how many copies were printed.
// "Print" records one numbered copy (the first is the Original, later ones are Reprints), then opens the print dialog.
// The server decides Original or Reprint; a reason is asked for a reprint when the owner's setting requires it.
// A lost answer is "not confirmed" (check status with the operation ID), never a success.

import { useEffect, useState } from 'react';
import { useParams } from 'react-router-dom';
import { gstInvoiceService, printService } from '../../services/gst/gstService';
import ThermalReceipt from '../../components/printing/ThermalReceipt.tsx';
import { UncertainNotice } from '../../components/common/StateNotices';
import { UncertainResult } from '../../services/operations/operationKey';
import { getApiError } from '../../api/apiError';
import TextReceipt from '../../components/printing/TextReceipt';
import { textColumns } from '../../services/printing/textReceipt';
import type { GstInvoiceSummary, PrintInvoiceResponse, PrintProfile } from '../../types/gst';

const DEFAULT_PROFILE: PrintProfile = { defaultFormat: 'thermal', receiptWidth: '80mm', footerText: '', reprintReasonRequired: false, shopId: null, counterId: null };

export default function ReceiptPrintPage() {
  const { saleId } = useParams<{ saleId: string }>();

  const [invoice, setInvoice] = useState<GstInvoiceSummary | null>(null);
  const [copies, setCopies] = useState(0);
  const [profile, setProfile] = useState<PrintProfile>(DEFAULT_PROFILE);
  const [reason, setReason] = useState('');
  const [result, setResult] = useState<PrintInvoiceResponse | null>(null);
  const [error, setError] = useState('');
  const [uncertainKey, setUncertainKey] = useState('');
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    if (!saleId) return;
    let live = true;
    (async () => {
      setLoading(true);
      try {
        const [inv, history, prof] = await Promise.all([
          gstInvoiceService.getGstInvoice(saleId),
          printService.getHistory(saleId).catch(() => []),
          printService.profile().catch(() => DEFAULT_PROFILE),
        ]);
        if (!live) return;
        setInvoice(inv);
        setCopies(history.length);
        setProfile(prof);
      } catch {
        if (live) setError('Could not load the invoice. It may not exist or you may not have access to its shop.');
      } finally {
        if (live) setLoading(false);
      }
    })();
    return () => { live = false; };
  }, [saleId]);

  // After a copy is recorded, open the print dialog once the receipt with its copy mark is on screen.
  useEffect(() => {
    if (!result) return;
    const timer = setTimeout(() => window.print(), 350);
    return () => clearTimeout(timer);
  }, [result]);

  const willReprint = copies > 0;
  const reasonMissing = willReprint && profile.reprintReasonRequired && reason.trim().length === 0;

  const print = async () => {
    if (!saleId || reasonMissing) return;
    setBusy(true);
    setError('');
    setUncertainKey('');
    try {
      const r = await printService.printInvoice(saleId, 'Thermal', willReprint ? reason : undefined);
      setResult(r);
      if (r.profile) setProfile(r.profile);
      setCopies(r.copyNumber ?? copies + 1);
    } catch (err) {
      if (err instanceof UncertainResult) setUncertainKey(err.operationKey);
      else setError(getApiError(err, 'The print could not be recorded.').message);
    } finally {
      setBusy(false);
    }
  };

  if (loading) {
    return (
      <div style={centerStyle}>
        <p style={{ color: '#6b7280', fontSize: '14px' }}>Preparing receipt…</p>
      </div>
    );
  }

  if (!invoice) {
    return (
      <div style={centerStyle}>
        <p role="alert" style={{ color: '#dc2626', fontSize: '14px' }}>{error || 'Invoice not found.'}</p>
        <button type="button" className="rms-button" onClick={() => window.close()}>Close</button>
      </div>
    );
  }

  const shownType = result ? result.printType : willReprint ? 'Reprint' : 'Original';
  const shownCopy = result ? result.copyNumber : willReprint ? copies + 1 : 1;

  return (
    <div className="rms-print-page">
      {/* Screen-only controls — hidden during print via CSS. P2 (productization): the bar in the design package's
          look; the printed receipt below is unchanged. */}
      <div className="no-print rms-print-bar">
        <span className="rms-print-status" data-testid="print-status">
          Invoice {invoice.invoiceNumber} · {result
            ? `copy ${result.copyNumber} recorded (${result.printType})`
            : copies === 0 ? 'not printed yet: this will be the original' : `printed ${copies} time(s): this will be reprint copy ${copies + 1}`}
        </span>
        {!result && willReprint && (
          <input
            aria-label="Reason for reprint"
            placeholder={profile.reprintReasonRequired ? 'Reason for reprint (required)' : 'Reason for reprint (optional)'}
            value={reason}
            maxLength={200}
            onChange={(e) => setReason(e.target.value)}
            className="rms-print-reason"
          />
        )}
        {!result
          ? <button type="button" className="rms-button rms-button-primary" onClick={() => void print()} disabled={busy || reasonMissing}>{busy ? 'Recording…' : 'Print'}</button>
          : <button type="button" className="rms-button rms-button-primary" onClick={() => window.print()}>Open print dialog again</button>}
        <button type="button" className="rms-button" onClick={() => window.close()}>Close</button>
        <span className="rms-muted">Paper: {profile.receiptWidth}</span>
      </div>
      {error && <p role="alert" className="no-print ui-note is-danger rms-print-note">{error}</p>}
      {uncertainKey && <div className="no-print" style={{ padding: '0 16px' }}><UncertainNotice operationKey={uncertainKey} /></div>}

      {/* The receipt — this is what gets printed */}
      <div className="rms-print-sheet">
        {textColumns(profile.receiptWidth) ? (
          // W5.1-2a: dot-matrix text layout chosen in the print profile
          <TextReceipt
            invoice={invoice}
            columns={textColumns(profile.receiptWidth)!}
            printType={shownType}
            copyNumber={shownType === 'Reprint' ? shownCopy : undefined}
            footerText={profile.footerText}
          />
        ) : (
          <ThermalReceipt
            invoice={invoice}
            printType={shownType}
            copyNumber={shownType === 'Reprint' ? shownCopy : undefined}
            width={profile.receiptWidth === '58mm' ? '58mm' : '80mm'}
            footerText={profile.footerText}
          />
        )}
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
