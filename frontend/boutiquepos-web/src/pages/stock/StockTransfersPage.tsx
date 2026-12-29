// P1 trial page (productization): the page layout of Aliya's design package (ui-page, filter panel, two steps side
// by side, tables) applied by hand; same calls, rules and texts. A list that did not load now says so (no "No transfers").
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
  const [failed, setFailed] = useState(false);
  const [history, setHistory] = useState<StockTransfer[]>([]);

  const loadHistory = () => stockPlacesService.transfers({ pageSize: 25 })
    .then(({ data }) => { setHistory(data.items); setFailed(false); })
    .catch(() => setFailed(true));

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
    <div className="ui-page is-form">
      <h1 className="ui-title">Stock transfer</h1>
      <p className="ui-sub">
        Move stock between shops and godowns. The total stock of the business does not change.
      </p>
      {error && <div role="alert" className="ui-note is-danger">{error}</div>}
      {message && <div role="status" className="ui-note is-success">{message}</div>}

      <div className="ui-panel ui-filters">
        <label>From
          <select aria-label="From" value={from} onChange={(e) => setFrom(e.target.value)}>
            <option value="">Choose…</option>
            {places.map((p) => <option key={placeValue(p)} value={placeValue(p)}>{p.label}</option>)}
          </select>
        </label>
        <label>To
          <select aria-label="To" value={to} onChange={(e) => setTo(e.target.value)}>
            <option value="">Choose…</option>
            {places.map((p) => <option key={placeValue(p)} value={placeValue(p)}>{p.label}</option>)}
          </select>
        </label>
        <label className="grow">Note
          <input aria-label="Note" style={{ width: '100%' }} value={note} onChange={(e) => setNote(e.target.value)} />
        </label>
      </div>

      <div className="ui-work">
      <section className="ui-panel ui-pick"><h3>1. Choose items</h3><ProductSearchPanel onSelect={addItem} /></section>
      <section className="ui-panel"><h3>2. Quantity to move</h3>
      {lines.length === 0 && <p className="ui-empty">Choose an item on the left. It appears here.</p>}
      {lines.length > 0 && (
        <div className="ui-table-wrap"><table className="ui-table" style={{ marginBottom: '12px' }}>
          <thead><tr><th>Item</th><th>Quantity (base unit)</th><th /></tr></thead>
          <tbody>
            {lines.map((l) => (
              <tr key={l.productVariantId}>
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
        </table></div>
      )}
      <button type="button" className="ui-button is-primary" disabled={busy || lines.length === 0} onClick={() => void submit()}>
        {busy ? 'Moving…' : 'Move stock'}
      </button>
      </section>
      </div>

      <h2 className="ui-title">Recent transfers</h2>
      {failed && <p role="alert" className="rms-error">Transfers could not be loaded. Refresh the page.</p>}
      {history.length === 0 ? !failed && <p>No transfers yet.</p> : (
        <div className="ui-panel is-flush ui-table-wrap"><table className="ui-table">
          <thead>
            <tr><th>Number</th><th>Date</th><th>From → to</th><th>Items</th><th>By</th></tr>
          </thead>
          <tbody>
            {history.map((t) => (
              <tr key={t.stockTransferId} data-testid={`transfer-${t.transferNumber}`} style={{ verticalAlign: 'top' }}>
                <td>{t.transferNumber}</td>
                <td>{new Date(t.postedAt).toLocaleString('en-IN', { dateStyle: 'medium', timeStyle: 'short' })}</td>
                <td>{t.fromLabel} → {t.toLabel}{t.note && <><br /><small>{t.note}</small></>}</td>
                <td>{t.lines.map((l) => <div key={l.lineNumber}>{l.quantity} × {l.productName} ({l.sku})</div>)}</td>
                <td>{t.createdByName ?? '—'}</td>
              </tr>
            ))}
          </tbody>
        </table></div>
      )}
    </div>
  );
}
