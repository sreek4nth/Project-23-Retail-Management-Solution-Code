// W1 slice 7a (NR-06/NR-07): five selling rates of one item, and what changed.
// Names come from company settings (real names: DEC-03). Billing does not use these rates yet.
import { useCallback, useEffect, useState } from 'react';
import { getApiError } from '../../api/apiError';
import { variantRateService } from '../../services/catalog/variantRateService';
import type { VariantRateChange } from '../../types/rates';

interface Props {
  productId: string;
  variantId: string;
  sku: string;
  canChange: boolean; // Owner or Manager
  onClose: () => void;
}

const money = (value: number | null) => (value === null ? 'none' : `₹${value.toFixed(2)}`);

export default function VariantRatesPanel({ productId, variantId, sku, canChange, onClose }: Props) {
  const [names, setNames] = useState<string[]>(['Rate 1', 'Rate 2', 'Rate 3', 'Rate 4', 'Rate 5']);
  const [prices, setPrices] = useState<string[] | null>(null); // as typed; '' = no rate
  const [history, setHistory] = useState<VariantRateChange[]>([]);
  const [error, setError] = useState('');
  const [message, setMessage] = useState('');
  const [saving, setSaving] = useState(false);

  const load = useCallback(async () => {
    setError('');
    try {
      const { data } = await variantRateService.getAll(productId, variantId);
      setPrices(data.map((r) => (r.price === null ? '' : String(r.price))));
      if (canChange) setHistory((await variantRateService.getHistory(productId, variantId)).data);
    } catch (err) {
      setError(getApiError(err).message);
    }
  }, [productId, variantId, canChange]);

  useEffect(() => {
    load();
    variantRateService.getNames().then(setNames).catch(() => {}); // default names stay
  }, [load]);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!prices) return;
    setSaving(true);
    setError('');
    setMessage('');
    try {
      await variantRateService.save(productId, variantId,
        prices.map((p, i) => ({ slot: i + 1, price: p.trim() === '' ? null : Number(p) })));
      setMessage('Rates saved.');
      await load();
    } catch (err) {
      setError(getApiError(err).message);
    } finally {
      setSaving(false);
    }
  };

  return (
    <section className="rms-card" style={{ marginTop: '16px' }} aria-label={`Rates of ${sku}`}>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: '8px' }}>
        <h3 style={{ margin: 0 }}>Rates of {sku}</h3>
        <button type="button" className="rms-button" onClick={onClose}>Close</button>
      </div>
      <p className="rms-muted">
        Up to five selling rates. Leave a rate empty for none. On a bill, the line uses the selling price unless a rate is chosen.
      </p>

      {error && <p className="rms-error" role="alert">{error}</p>}
      {message && <p className="rms-success" role="status">{message}</p>}
      {prices === null && !error && <p>Loading...</p>}

      {prices && (
        <form className="rms-form" onSubmit={handleSubmit}>
          {prices.map((p, i) => (
            <label key={i}>
              {names[i]} (₹)
              <input
                type="number"
                min="0"
                step="0.01"
                value={p}
                disabled={!canChange}
                onChange={(e) => setPrices((prev) => prev!.map((x, j) => (j === i ? e.target.value : x)))}
              />
            </label>
          ))}
          {canChange && (
            <button type="submit" className="rms-button rms-button-primary" disabled={saving}>Save rates</button>
          )}
        </form>
      )}

      {canChange && history.length > 0 && (
        <>
          <h4 style={{ margin: '16px 0 8px 0' }}>Changes</h4>
          <div className="rms-table-wrap">
            <table className="rms-table">
              <thead>
                <tr><th>When</th><th>Rate</th><th>From</th><th>To</th><th>By</th></tr>
              </thead>
              <tbody>
                {history.map((h, i) => (
                  <tr key={i}>
                    <td>{new Date(h.changedAt).toLocaleString()}</td>
                    <td>{names[h.slot - 1]}</td>
                    <td>{money(h.oldPrice)}</td>
                    <td>{money(h.newPrice)}</td>
                    <td>{h.changedByName ?? '—'}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </>
      )}
    </section>
  );
}
