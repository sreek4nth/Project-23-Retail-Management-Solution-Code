// W2 slice 8b (NR-14; check W2-03): move stock between shops and godowns, and the transfer history.
// The server checks ManageStock in both shops and that the "from" place has enough.
import { useEffect, useState } from 'react';
import ProductSearchPanel from '../../components/billing/ProductSearchPanel';
import { getApiError } from '../../api/apiError';
import { parsePlace, placeValue, stockPlacesService } from '../../services/stock/stockPlacesService';
import type { SellableProductSearchResult } from '../../types/billing';
import type { StockPlace, StockTransfer } from '../../types/stockPlaces';

interface DraftLine { productVariantId: string; productName: string; sku: string; quantity: string }

// Lines ready to send, or an error text.
export function toTransferLines(lines: DraftLine[]): { lines: { productVariantId: string; quantity: number }[] } | { error: string } {
  if (lines.length === 0) return { error: 'Add at least one item.' };
  const out: { productVariantId: string; quantity: number }[] = [];
  for (const l of lines) {
    const n = Number(l.quantity);
    if (!/^\d+(\.\d{1,3})?$/.test(l.quantity.trim()) || n <= 0) return { error: `Enter a quantity above zero for ${l.sku}.` };
    out.push({ productVariantId: l.productVariantId, quantity: n });
  }
  return { lines: out };
}

export default function StockTransfersPage() {
  const [places, setPlaces] = useState<StockPlace[]>([]);
  const [from, setFrom] = useState('');
  const [to, setTo] = useState('');
  const [lines, setLines] = useState<DraftLine[]>([]);
  const [note, setNote] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [message, setMessage] = useState<string | null>(null);
  const [history, setHistory] = useState<StockTransfer[]>([]);

  const loadHistory = () => stockPlacesService.transfers({ pageSize: 25 })
    .then(({ data }) => setHistory(data.items))
    .catch(() => {});

  useEffect(() => {
    stockPlacesService.places()
      .then(({ data }) => setPlaces(data))
      .catch((err) => setError(getApiError(err, 'Could not load shops and godowns.').message));
    void loadHistory();
  }, []);

  const addItem = (item: SellableProductSearchResult) =>
    setLines((prev) => prev.some((l) => l.productVariantId === item.productVariantId) ? prev
      : [...prev, { productVariantId: item.productVariantId, productName: item.productName, sku: item.sku, quantity: '1' }]);

  const submit = async () => {
    setError(null);
    setMessage(null);
    const f = parsePlace(from);
    const t = parsePlace(to);
    if (!f || !t) { setError('Choose where the stock comes from and where it goes.'); return; }
    if (from === to) { setError('Choose two different places.'); return; }
    const ready = toTransferLines(lines);
    if ('error' in ready) { setError(ready.error); return; }
    setBusy(true);
    try {
      const done = await stockPlacesService.postTransfer({
        fromKind: f.kind, fromLocationId: f.locationId, toKind: t.kind, toLocationId: t.locationId,
        note: note.trim() || undefined, lines: ready.lines,
      });
      setMessage(`Moved: ${done.transferNumber} (${done.fromLabel} → ${done.toLabel}).`);
      setLines([]);
      setNote('');
      void loadHistory();
    } catch (err) {
      setError(getApiError(err, 'Could not move the stock.').message);
    } finally {
      setBusy(false);
    }
  };

  return (
    <div style={{ padding: '24px', maxWidth: '1000px' }}>
      <h1 style={{ margin: '0 0 4px' }}>Stock transfer</h1>
      <p style={{ margin: '0 0 16px', color: 'var(--rs-neutral-600)', fontSize: '13px' }}>
        Move stock between shops and godowns. The total stock of the business does not change.
      </p>
      {error && <div role="alert" style={{ color: 'var(--rs-danger)', marginBottom: '12px' }}>{error}</div>}
      {message && <div role="status" style={{ color: 'var(--rs-success, #15803d)', marginBottom: '12px' }}>{message}</div>}

      <div style={{ display: 'flex', gap: '12px', flexWrap: 'wrap', marginBottom: '12px' }}>
        <label>From<br />
          <select aria-label="From" value={from} onChange={(e) => setFrom(e.target.value)}>
            <option value="">Choose…</option>
            {places.map((p) => <option key={placeValue(p)} value={placeValue(p)}>{p.label}</option>)}
          </select>
        </label>
        <label>To<br />
          <select aria-label="To" value={to} onChange={(e) => setTo(e.target.value)}>
            <option value="">Choose…</option>
            {places.map((p) => <option key={placeValue(p)} value={placeValue(p)}>{p.label}</option>)}
          </select>
        </label>
        <label style={{ flex: 1, minWidth: '200px' }}>Note<br />
          <input aria-label="Note" style={{ width: '100%' }} value={note} onChange={(e) => setNote(e.target.value)} />
        </label>
      </div>

      <div style={{ marginBottom: '12px' }}><ProductSearchPanel onSelect={addItem} /></div>
      {lines.length > 0 && (
        <table style={{ width: '100%', borderCollapse: 'collapse', marginBottom: '12px' }}>
          <thead><tr style={{ textAlign: 'left' }}><th>Item</th><th>Quantity (base unit)</th><th /></tr></thead>
          <tbody>
            {lines.map((l) => (
              <tr key={l.productVariantId} style={{ borderTop: '1px solid var(--rs-neutral-200)' }}>
                <td>{l.productName}<br /><small>{l.sku}</small></td>
                <td>
                  <input aria-label={`Quantity ${l.sku}`} inputMode="decimal" style={{ width: '90px' }} value={l.quantity}
                    onChange={(e) => setLines((prev) => prev.map((x) => x.productVariantId === l.productVariantId ? { ...x, quantity: e.target.value } : x))} />
                </td>
                <td>
                  <button type="button" className="rms-button"
                    onClick={() => setLines((prev) => prev.filter((x) => x.productVariantId !== l.productVariantId))}>Remove</button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      <button type="button" className="rms-button" disabled={busy || lines.length === 0} onClick={() => void submit()}>
        {busy ? 'Moving…' : 'Move stock'}
      </button>

      <h2 style={{ marginTop: '32px' }}>Recent transfers</h2>
      {history.length === 0 ? <p>No transfers yet.</p> : (
        <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '13px' }}>
          <thead>
            <tr style={{ textAlign: 'left' }}><th>Number</th><th>Date</th><th>From → To</th><th>Items</th><th>By</th></tr>
          </thead>
          <tbody>
            {history.map((t) => (
              <tr key={t.stockTransferId} data-testid={`transfer-${t.transferNumber}`} style={{ borderTop: '1px solid var(--rs-neutral-200)', verticalAlign: 'top' }}>
                <td>{t.transferNumber}</td>
                <td>{new Date(t.postedAt).toLocaleString('en-IN', { dateStyle: 'medium', timeStyle: 'short' })}</td>
                <td>{t.fromLabel} → {t.toLabel}{t.note && <><br /><small>{t.note}</small></>}</td>
                <td>{t.lines.map((l) => <div key={l.lineNumber}>{l.quantity} × {l.productName} ({l.sku})</div>)}</td>
                <td>{t.createdByName ?? '—'}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </div>
  );
}
