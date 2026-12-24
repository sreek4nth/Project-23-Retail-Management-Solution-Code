// W5 slice 3 (W5-03): test print. Prints a sample marked "TEST PRINT - NOT A BILL" with the print profile of this
// counter (open shift) or the business defaults, to check the paper width and the printer. It records only an audit
// line; no invoice, sale or stock is touched. The real printer qualification needs the customer's device (DEC-09).
import { useEffect, useState } from 'react';
import ThermalReceipt from '../../components/printing/ThermalReceipt.tsx';
import A4Document from '../../components/documents/A4Document';
import TextReceipt from '../../components/printing/TextReceipt';
import { textColumns } from '../../services/printing/textReceipt';
import { printService } from '../../services/gst/gstService';
import { getApiError } from '../../api/apiError';
import type { GstInvoiceSummary, PrintProfile, ReceiptFormat, TestPrintResponse } from '../../types/gst';

const sample = (when: string): GstInvoiceSummary => ({
  saleId: 'test',
  invoiceNumber: 'TEST-PRINT',
  invoiceDate: when.slice(0, 10),
  postedAt: when,
  gstType: 'Intrastate',
  supplierGstin: 'TEST PRINT - NOT A BILL',
  legalBusinessName: 'Printer test',
  items: [{
    productName: 'Sample line (not a sale)', sku: 'TEST', hsnCode: '', quantity: 1, unitPrice: 0, lineDiscountAmount: 0,
    taxableAmount: 0, gstRatePercent: 0, totalGstAmount: 0, cgstRate: 0, cgstAmount: 0, sgstRate: 0, sgstAmount: 0,
    igstRate: 0, igstAmount: 0, lineTotal: 0,
  }],
  subTotal: 0, itemDiscountTotal: 0, invoiceDiscountAmount: 0, taxableTotal: 0,
  totalCgst: 0, totalSgst: 0, totalIgst: 0, totalGst: 0, grandTotal: 0, payments: [],
});

export default function TestPrintPage() {
  const [format, setFormat] = useState<ReceiptFormat>('Thermal');
  const [profile, setProfile] = useState<PrintProfile | null>(null);
  const [result, setResult] = useState<TestPrintResponse | null>(null);
  const [error, setError] = useState('');

  useEffect(() => {
    printService.profile().then((p) => { setProfile(p); setFormat(p.defaultFormat === 'a4' ? 'A4' : 'Thermal'); }).catch(() => setProfile(null));
  }, []);

  useEffect(() => {
    if (!result) return;
    const t = setTimeout(() => window.print(), 300);
    return () => clearTimeout(t);
  }, [result]);

  const run = async () => {
    setError('');
    try {
      setResult(await printService.testPrint(format));
    } catch (err) {
      setError(getApiError(err, 'The test print could not be started.').message);
    }
  };

  const used = result?.profile ?? profile;
  const when = result?.printedAt ?? new Date().toISOString();
  const controls = (
    <div className="no-print" style={{ background: '#f9fafb', borderBottom: '1px solid #e5e7eb', padding: '10px 16px', display: 'flex', gap: '10px', alignItems: 'center', flexWrap: 'wrap' }}>
      <strong style={{ fontSize: '13px' }}>Test print</strong>
      <label style={{ fontSize: '13px' }}>Format{' '}
        <select aria-label="Format" value={format} onChange={(e) => { setFormat(e.target.value as ReceiptFormat); setResult(null); }}>
          <option value="Thermal">Thermal receipt</option>
          <option value="A4">A4 page</option>
        </select>
      </label>
      <button type="button" onClick={() => void run()}>Print test page</button>
      <button type="button" onClick={() => window.close()}>Close</button>
      <span style={{ fontSize: '12px', color: '#6b7280' }}>
        Paper: {format === 'A4' ? 'A4' : (used?.receiptWidth ?? '80mm')} · {result ? `recorded at ${new Date(result.printedAt).toLocaleTimeString('en-IN')}${result.shopLabel ? ` for ${result.shopLabel}` : ''}` : 'nothing is recorded until you print'}
      </span>
      {error && <span role="alert" style={{ color: '#dc2626', fontSize: '12px' }}>{error}</span>}
    </div>
  );

  if (format === 'A4') {
    return (
      <div>
        {controls}
        <A4Document title="Test print" onPrint={() => void run()}>
          <div data-testid="test-a4" style={{ textAlign: 'center', marginTop: '40mm' }}>
            <div style={{ fontSize: '20pt', fontWeight: 700 }}>TEST PRINT - NOT A BILL</div>
            <p>A4 page check: the border below should be fully visible.</p>
            <div style={{ border: '2px solid #000', height: '120mm', margin: '10mm 0' }} />
            <p>{new Date(when).toLocaleString('en-IN')}{result?.printedBy ? ` · ${result.printedBy}` : ''}</p>
          </div>
        </A4Document>
      </div>
    );
  }
  return (
    <div>
      {controls}
      <div style={{ padding: '12px 0' }} data-testid="test-thermal">
        {textColumns(used?.receiptWidth) ? (
          // W5.1-2a: dot-matrix text layout chosen in the print profile
          <TextReceipt invoice={sample(when)} columns={textColumns(used?.receiptWidth)!} printType="Original" testPrint footerText={used?.footerText ?? ''} />
        ) : (
          <ThermalReceipt invoice={sample(when)} printType="Original" testPrint width={used?.receiptWidth === '58mm' ? '58mm' : '80mm'} footerText={used?.footerText ?? ''} />
        )}
      </div>
    </div>
  );
}
