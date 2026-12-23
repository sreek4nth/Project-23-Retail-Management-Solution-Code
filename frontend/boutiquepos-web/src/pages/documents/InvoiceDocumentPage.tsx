// W2 slice 9 (NR-21; check W2-04): A4 tax invoice / PDF of a posted sale, from the saved invoice
// snapshot (issuer, lines, rates, tax). Read only: it records no print and changes nothing.
// The thermal receipt print (with print history) stays on the existing receipt page.
import { useEffect, useState } from 'react';
import { useParams } from 'react-router-dom';
import { gstInvoiceService, printService } from '../../services/gst/gstService';
import { UncertainNotice } from '../../components/common/StateNotices';
import { UncertainResult } from '../../services/operations/operationKey';
import { getApiError } from '../../api/apiError';
import { quantityLabel } from '../../services/billing/quantityLabel';
import A4Document, { cell, inr, num } from '../../components/documents/A4Document';
import type { GstInvoiceSummary } from '../../types/gst';

export function InvoiceDocument({ invoice: i, copyNumber }: { invoice: GstInvoiceSummary; copyNumber?: number }) {
  const igst = i.totalIgst > 0;
  return (
    <>
      {copyNumber !== undefined && copyNumber > 1 && (
        <div data-testid="doc-copy" style={{ textAlign: 'right', fontWeight: 700, marginBottom: '6px' }}>DUPLICATE · COPY {copyNumber}</div>
      )}
      {i.cancelledAt && (
        <div data-testid="doc-void" style={{ border: '2px solid #b91c1c', color: '#b91c1c', padding: '6px', textAlign: 'center', fontWeight: 700, marginBottom: '10px' }}>
          VOID – invoice cancelled on {new Date(i.cancelledAt).toLocaleDateString('en-IN')}
        </div>
      )}
      <div style={{ display: 'flex', justifyContent: 'space-between', gap: '16px', marginBottom: '12px' }}>
        <div>
          <div style={{ fontSize: '15pt', fontWeight: 700 }}>{i.legalBusinessName}</div>
          <div>GSTIN: {i.supplierGstin}</div>
        </div>
        <div style={{ textAlign: 'right' }}>
          <div style={{ fontSize: '15pt', fontWeight: 700 }}>TAX INVOICE</div>
          <div>{i.invoiceNumber}</div>
          <div>Date: {new Date(i.invoiceDate).toLocaleDateString('en-IN')}
            {i.postedAt && `, ${new Date(i.postedAt).toLocaleTimeString('en-IN', { hour: '2-digit', minute: '2-digit' })}`}</div>
        </div>
      </div>
      <div style={{ marginBottom: '10px' }}><strong>Bill to:</strong> {i.customerName || 'Walk-in customer'}</div>
      <table>
        <thead>
          <tr>
            <th>#</th><th>Item</th><th>HSN</th><th style={{ textAlign: 'right' }}>Qty</th><th style={{ textAlign: 'right' }}>Rate</th>
            <th style={{ textAlign: 'right' }}>Disc.</th><th style={{ textAlign: 'right' }}>Taxable</th>
            {igst ? <th style={{ textAlign: 'right' }}>IGST</th> : <><th style={{ textAlign: 'right' }}>CGST</th><th style={{ textAlign: 'right' }}>SGST</th></>}
            <th style={{ textAlign: 'right' }}>Amount</th>
          </tr>
        </thead>
        <tbody>
          {i.items.map((l, n) => (
            <tr key={`${l.sku}-${n}`} data-testid={`doc-line-${l.sku}`}>
              <td style={cell}>{n + 1}</td>
              <td style={cell}>{l.productName}<br /><small>{l.sku}</small></td>
              <td style={cell}>{l.hsnCode}</td>
              <td style={num}>{quantityLabel(l)}</td>
              <td style={num}>{inr(l.unitPrice)}</td>
              <td style={num}>{l.lineDiscountAmount > 0 ? inr(l.lineDiscountAmount) : '—'}</td>
              <td style={num}>{inr(l.taxableAmount)}</td>
              {igst ? <td style={num}>{l.igstRate}%<br />{inr(l.igstAmount)}</td>
                : <><td style={num}>{l.cgstRate}%<br />{inr(l.cgstAmount)}</td><td style={num}>{l.sgstRate}%<br />{inr(l.sgstAmount)}</td></>}
              <td style={num}>{inr(l.lineTotal)}</td>
            </tr>
          ))}
        </tbody>
      </table>
      <table style={{ width: '50%', marginLeft: 'auto', marginTop: '10px' }}>
        <tbody>
          {i.invoiceDiscountAmount > 0 && <tr><td style={cell}>Bill discount</td><td style={num}>−{inr(i.invoiceDiscountAmount)}</td></tr>}
          <tr><td style={cell}>Taxable value</td><td style={num}>{inr(i.taxableTotal)}</td></tr>
          {igst ? <tr><td style={cell}>IGST</td><td style={num}>{inr(i.totalIgst)}</td></tr>
            : <><tr><td style={cell}>CGST</td><td style={num}>{inr(i.totalCgst)}</td></tr><tr><td style={cell}>SGST</td><td style={num}>{inr(i.totalSgst)}</td></tr></>}
          <tr><td style={{ ...cell, fontWeight: 700 }}>Total</td><td style={{ ...num, fontWeight: 700 }} data-testid="doc-total">{inr(i.grandTotal)}</td></tr>
        </tbody>
      </table>
      {i.payments.length > 0 && (
        <p style={{ marginTop: '10px' }}><strong>Paid:</strong> {i.payments.map((p) => `${p.paymentMode} ${inr(p.amount)}`).join(', ')}</p>
      )}
      <p style={{ marginTop: '24px', fontSize: '9pt', color: '#444' }}>Copy of the posted invoice.</p>
    </>
  );
}

// W5 slice 3 (W5-03): "Print / Save as PDF" first records one numbered copy of the SAME posted invoice (A4), then
// opens the print dialog. Opening the page records nothing. A reprint shows "DUPLICATE · COPY n"; a reason is asked
// when the owner's setting requires it. A lost answer is "not confirmed", never a success.
export default function InvoiceDocumentPage() {
  const { saleId } = useParams<{ saleId: string }>();
  const [invoice, setInvoice] = useState<GstInvoiceSummary | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [copies, setCopies] = useState(0);
  const [reasonRequired, setReasonRequired] = useState(false);
  const [reason, setReason] = useState('');
  const [copyNumber, setCopyNumber] = useState<number | undefined>(undefined);
  const [notice, setNotice] = useState('');
  const [uncertainKey, setUncertainKey] = useState('');
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    if (!saleId) return;
    gstInvoiceService.getGstInvoice(saleId).then(setInvoice)
      .catch(() => setError('Could not load the invoice. It may not exist or you may not have access to its shop.'));
    printService.getHistory(saleId).then((h) => setCopies(h.length)).catch(() => setCopies(0));
    printService.profile().then((p) => setReasonRequired(p.reprintReasonRequired)).catch(() => setReasonRequired(false));
  }, [saleId]);

  const reprint = copies > 0;
  const reasonMissing = reprint && reasonRequired && reason.trim().length === 0;

  const record = async () => {
    if (!saleId || reasonMissing) return;
    setBusy(true);
    setNotice('');
    setUncertainKey('');
    try {
      const r = await printService.printInvoice(saleId, 'A4', reprint ? reason : undefined);
      setCopyNumber(r.copyNumber);
      setCopies(r.copyNumber ?? copies + 1);
      setReason('');
      setTimeout(() => window.print(), 300);
    } catch (err) {
      if (err instanceof UncertainResult) setUncertainKey(err.operationKey);
      else setNotice(getApiError(err, 'The print could not be recorded.').message);
    } finally {
      setBusy(false);
    }
  };

  if (error) return <p role="alert" style={{ padding: '24px', color: 'var(--rs-danger)' }}>{error}</p>;
  if (!invoice) return <p style={{ padding: '24px' }}>Loading…</p>;
  const actions = (
    <>
      <span data-testid="doc-copies" style={{ fontSize: '12px', alignSelf: 'center' }}>
        {copies === 0 ? 'Not printed yet' : `Printed ${copies} time(s)`}
      </span>
      {reprint && (
        <input aria-label="Reason for reprint" value={reason} maxLength={200} onChange={(e) => setReason(e.target.value)}
          placeholder={reasonRequired ? 'Reason for reprint (required)' : 'Reason for reprint (optional)'} />
      )}
      {notice && <span role="alert" style={{ color: 'var(--rs-danger)', fontSize: '12px', alignSelf: 'center' }}>{notice}</span>}
      {uncertainKey && <UncertainNotice operationKey={uncertainKey} />}
    </>
  );
  return (
    <A4Document title={`Invoice ${invoice.invoiceNumber}`} onPrint={() => void record()} actions={actions} printDisabled={busy || reasonMissing}>
      <InvoiceDocument invoice={invoice} copyNumber={copyNumber} />
    </A4Document>
  );
}
