// W2 slice 9 (NR-21; check W2-04): printable / PDF estimate. Shows the saved estimate exactly as
// priced (snapshot lines and totals); it is not a tax invoice. Read only.
import { useEffect, useState } from 'react';
import { useParams } from 'react-router-dom';
import { getApiError } from '../../api/apiError';
import { estimatesService, ESTIMATE_STATUS_TEXT } from '../../services/estimates/estimatesService';
import { quantityLabel } from '../../services/billing/quantityLabel';
import A4Document, { cell, inr, num } from '../../components/documents/A4Document';
import type { Estimate } from '../../types/estimates';

export function EstimateDocument({ estimate: e }: { estimate: Estimate }) {
  return (
    <>
      <div style={{ display: 'flex', justifyContent: 'space-between', gap: '16px', marginBottom: '12px' }}>
        <div>
          <div style={{ fontSize: '15pt', fontWeight: 700 }}>{e.sellerName || 'Business name not set'}</div>
          {e.sellerGstin && <div>GSTIN: {e.sellerGstin}</div>}
          {e.shopLabel && <div>{e.shopLabel}</div>}
        </div>
        <div style={{ textAlign: 'right' }}>
          <div style={{ fontSize: '15pt', fontWeight: 700 }}>ESTIMATE</div>
          <div>{e.estimateNumber}</div>
          <div>Date: {new Date(e.createdAt).toLocaleDateString('en-IN')}</div>
          {e.status !== 'Draft' && <div data-testid="doc-status">Status: {ESTIMATE_STATUS_TEXT[e.status]}</div>}
        </div>
      </div>
      <div style={{ marginBottom: '10px' }}>
        <strong>To:</strong> {e.customerName || '—'}{e.customerPhone ? ` · ${e.customerPhone}` : ''}
      </div>
      <table>
        <thead>
          <tr>
            <th>#</th><th>Item</th><th>HSN</th><th style={{ textAlign: 'right' }}>Qty</th><th style={{ textAlign: 'right' }}>Rate</th>
            <th style={{ textAlign: 'right' }}>Taxable</th><th style={{ textAlign: 'right' }}>GST</th><th style={{ textAlign: 'right' }}>Amount</th>
          </tr>
        </thead>
        <tbody>
          {e.lines.map((l) => (
            <tr key={l.lineId} data-testid={`doc-line-${l.sku}`}>
              <td style={cell}>{l.lineNumber}</td>
              <td style={cell}>{l.productName}<br /><small>{l.sku}{l.rateName ? ` · ${l.rateName}` : ''}</small></td>
              <td style={cell}>{l.hsnCode ?? ''}</td>
              <td style={num}>{quantityLabel({ quantity: l.quantity, enteredUnitCode: l.enteredUnitCode, enteredQuantity: l.enteredQuantity })}</td>
              <td style={num}>{inr(l.unitPrice)}</td>
              <td style={num}>{inr(l.taxableAmount)}</td>
              <td style={num}>{l.gstRate}%<br />{inr(l.gstAmount)}</td>
              <td style={num}>{inr(l.lineTotal)}</td>
            </tr>
          ))}
        </tbody>
      </table>
      <table style={{ width: '50%', marginLeft: 'auto', marginTop: '10px' }}>
        <tbody>
          <tr><td style={cell}>Taxable value</td><td style={num}>{inr(e.taxableTotal)}</td></tr>
          <tr><td style={cell}>GST</td><td style={num}>{inr(e.gstTotal)}</td></tr>
          <tr><td style={{ ...cell, fontWeight: 700 }}>Total</td><td style={{ ...num, fontWeight: 700 }} data-testid="doc-total">{inr(e.grandTotal)}</td></tr>
        </tbody>
      </table>
      {e.notes && <p style={{ marginTop: '12px' }}><strong>Notes:</strong> {e.notes}</p>}
      <p style={{ marginTop: '24px', fontSize: '9pt', color: '#444' }}>
        This is an estimate, not a tax invoice. Prices are as on the date above.
      </p>
    </>
  );
}

export default function EstimateDocumentPage() {
  const { id } = useParams<{ id: string }>();
  const [estimate, setEstimate] = useState<Estimate | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!id) return;
    estimatesService.get(id).then(({ data }) => setEstimate(data))
      .catch((err) => setError(getApiError(err, 'Could not load the estimate.').message));
  }, [id]);

  if (error) return <p role="alert" style={{ padding: '24px', color: 'var(--rs-danger)' }}>{error}</p>;
  if (!estimate) return <p style={{ padding: '24px' }}>Loading…</p>;
  return <A4Document title={`Estimate ${estimate.estimateNumber}`}><EstimateDocument estimate={estimate} /></A4Document>;
}
