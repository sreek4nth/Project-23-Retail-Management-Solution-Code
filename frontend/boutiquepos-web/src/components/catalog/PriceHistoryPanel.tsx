// W1 slice 7b (NR-07): prices an item was really sold and bought at (newest 50 of each), read only.
// Click a customer or supplier name to see only that one. Shows cost, so the page shows it to Owner/Manager only.
import { useEffect, useState } from 'react';
import { getApiError } from '../../api/apiError';
import { variantRateService } from '../../services/catalog/variantRateService';
import type { PriceHistory } from '../../types/rates';

interface Props {
  productId: string;
  variantId: string;
  sku: string;
  onClose: () => void;
}

type Filter = { customerId?: string; supplierId?: string; label?: string };

const money = (value: number) => `₹${value.toFixed(2)}`;
const linkStyle: React.CSSProperties = {
  background: 'none', border: 'none', padding: 0, color: 'var(--rs-primary)', cursor: 'pointer', textDecoration: 'underline', font: 'inherit',
};

export default function PriceHistoryPanel({ productId, variantId, sku, onClose }: Props) {
  const [history, setHistory] = useState<PriceHistory | null>(null);
  const [filter, setFilter] = useState<Filter>({});
  const [error, setError] = useState('');

  useEffect(() => {
    let stale = false;
    setHistory(null);
    setError('');
    variantRateService.getPriceHistory(productId, variantId, { customerId: filter.customerId, supplierId: filter.supplierId })
      .then(({ data }) => { if (!stale) setHistory(data); })
      .catch((err) => { if (!stale) setError(getApiError(err).message); });
    return () => { stale = true; };
  }, [productId, variantId, filter.customerId, filter.supplierId]);

  return (
    <section className="rms-card" style={{ marginTop: '16px' }} aria-label={`Price history of ${sku}`}>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: '8px' }}>
        <h3 style={{ margin: 0 }}>Price history of {sku}</h3>
        <button type="button" className="rms-button" onClick={onClose}>Close</button>
      </div>
      <p className="rms-muted">
        From saved bills, goods receipts and stock entries (newest 50 of each). Quantities are in the base unit.
      </p>

      {filter.label && (
        <p>
          Showing only <strong>{filter.label}</strong>.{' '}
          <button type="button" style={linkStyle} onClick={() => setFilter({})}>Show all</button>
        </p>
      )}
      {error && <p className="rms-error" role="alert">{error}</p>}
      {history === null && !error && <p>Loading...</p>}

      {history && !filter.supplierId && (
        <>
          <h4 style={{ margin: '12px 0 8px 0' }}>Sold at</h4>
          {history.sold.length === 0 ? (
            <p className="rms-muted">No sales yet.</p>
          ) : (
            <div className="rms-table-wrap">
              <table className="rms-table">
                <thead>
                  <tr><th>Date</th><th>Invoice</th><th>Customer</th><th>Qty</th><th>Price</th><th>Discount</th></tr>
                </thead>
                <tbody>
                  {history.sold.map((s, i) => (
                    <tr key={i}>
                      <td>{s.date}</td>
                      <td>{s.invoiceNumber ?? '—'}</td>
                      <td>
                        {s.customerId && !filter.customerId ? (
                          <button type="button" style={linkStyle} onClick={() => setFilter({ customerId: s.customerId!, label: s.customerName })}>
                            {s.customerName}
                          </button>
                        ) : s.customerName}
                      </td>
                      <td>{s.quantity}</td>
                      <td>{money(s.unitPrice)}{s.taxInclusive ? ' incl. GST' : ''}</td>
                      <td>{s.lineDiscountAmount ? money(s.lineDiscountAmount) : '—'}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </>
      )}

      {history && !filter.customerId && (
        <>
          <h4 style={{ margin: '16px 0 8px 0' }}>Bought at</h4>
          {history.bought.length === 0 ? (
            <p className="rms-muted">No purchases yet.</p>
          ) : (
            <div className="rms-table-wrap">
              <table className="rms-table">
                <thead>
                  <tr><th>Date</th><th>From</th><th>Reference</th><th>Supplier</th><th>Qty</th><th>Cost</th></tr>
                </thead>
                <tbody>
                  {history.bought.map((b, i) => (
                    <tr key={i}>
                      <td>{b.date}</td>
                      <td>{b.source}</td>
                      <td>{b.reference ?? '—'}</td>
                      <td>
                        {b.supplierId && !filter.supplierId ? (
                          <button type="button" style={linkStyle} onClick={() => setFilter({ supplierId: b.supplierId!, label: b.supplierName ?? 'this supplier' })}>
                            {b.supplierName}
                          </button>
                        ) : b.supplierName ?? '—'}
                      </td>
                      <td>{b.quantity}</td>
                      <td>{money(b.unitCost)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </>
      )}
    </section>
  );
}
