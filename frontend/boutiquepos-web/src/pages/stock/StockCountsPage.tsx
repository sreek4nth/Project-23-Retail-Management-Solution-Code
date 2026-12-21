// W2 slice 8c (NR-14; check W2-03): count stock at a shop or godown. Nothing changes until another
// manager or the owner approves the count; the server checks permissions and decides once.
import { useEffect, useState } from 'react';
import ProductSearchPanel from '../../components/billing/ProductSearchPanel';
import { getApiError } from '../../api/apiError';
import { useAuth } from '../../auth/useAuth';
import { parsePlace, placeValue, stockPlacesService } from '../../services/stock/stockPlacesService';
import type { SellableProductSearchResult } from '../../types/billing';
import type { StockCount, StockPlace } from '../../types/stockPlaces';

interface CountLine { productVariantId: string; productName: string; sku: string; counted: string }

const STATUS_TEXT = { Submitted: 'Waiting for approval', Approved: 'Approved', Rejected: 'Rejected' } as const;
const qty = (n: number) => n.toLocaleString('en-IN', { maximumFractionDigits: 3 });

// Lines ready to send, or an error text.
export function toCountLines(lines: CountLine[]): { lines: { productVariantId: string; countedQuantity: number }[] } | { error: string } {
  if (lines.length === 0) return { error: 'Add at least one counted item.' };
  const out: { productVariantId: string; countedQuantity: number }[] = [];
  for (const l of lines) {
    if (!/^\d+(\.\d{1,3})?$/.test(l.counted.trim())) return { error: `Enter the counted quantity for ${l.sku} (0 or more).` };
    out.push({ productVariantId: l.productVariantId, countedQuantity: Number(l.counted) });
  }
  return { lines: out };
}

export default function StockCountsPage() {
  const { user } = useAuth();
  const canDecide = user?.role === 'BoutiqueOwner' || user?.role === 'StoreManager' || user?.role === 'SuperAdmin';
  const [places, setPlaces] = useState<StockPlace[]>([]);
  const [place, setPlace] = useState('');
  const [lines, setLines] = useState<CountLine[]>([]);
  const [note, setNote] = useState('');
  const [counts, setCounts] = useState<StockCount[]>([]);
  const [open, setOpen] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [message, setMessage] = useState<string | null>(null);

  const loadCounts = () => stockPlacesService.counts({ pageSize: 25 }).then(({ data }) => setCounts(data.items)).catch(() => {});

  useEffect(() => {
    stockPlacesService.places().then(({ data }) => setPlaces(data))
      .catch((err) => setError(getApiError(err, 'Could not load shops and godowns.').message));
    void loadCounts();
  }, []);

  const addItem = (item: SellableProductSearchResult) =>
    setLines((prev) => prev.some((l) => l.productVariantId === item.productVariantId) ? prev
      : [...prev, { productVariantId: item.productVariantId, productName: item.productName, sku: item.sku, counted: '' }]);

  const submit = async () => {
    setError(null); setMessage(null);
    const at = parsePlace(place);
    if (!at) { setError('Choose the shop or godown you counted.'); return; }
    const ready = toCountLines(lines);
    if ('error' in ready) { setError(ready.error); return; }
    setBusy(true);
    try {
      const { data } = await stockPlacesService.submitCount({ kind: at.kind, locationId: at.locationId, note: note.trim() || undefined, lines: ready.lines });
      setMessage(`${data.countNumber} sent for approval. Stock changes only after approval.`);
      setLines([]); setNote(''); setOpen(data.stockCountId);
      void loadCounts();
    } catch (err) {
      setError(getApiError(err, 'Could not send the count.').message);
    } finally {
      setBusy(false);
    }
  };

  const decide = async (c: StockCount, approve: boolean) => {
    setError(null); setMessage(null); setBusy(true);
    try {
      const { data } = approve ? await stockPlacesService.approveCount(c.stockCountId) : await stockPlacesService.rejectCount(c.stockCountId);
      setMessage(`${data.countNumber}: ${STATUS_TEXT[data.status].toLowerCase()}.`);
      void loadCounts();
    } catch (err) {
      setError(getApiError(err, 'Could not save the decision.').message);
    } finally {
      setBusy(false);
    }
  };

  return (
    <div style={{ padding: '24px', maxWidth: '1000px' }}>
      <h1 style={{ margin: '0 0 4px' }}>Stock count</h1>
      <p style={{ margin: '0 0 16px', color: 'var(--rs-neutral-600)', fontSize: '13px' }}>
        Count what is on the shelf. Stock changes only after another manager or the owner approves.
      </p>
      {error && <div role="alert" style={{ color: 'var(--rs-danger)', marginBottom: '12px' }}>{error}</div>}
      {message && <div role="status" style={{ color: 'var(--rs-success, #15803d)', marginBottom: '12px' }}>{message}</div>}

      <div style={{ display: 'flex', gap: '12px', flexWrap: 'wrap', marginBottom: '12px' }}>
        <label>Counted at<br />
          <select aria-label="Counted at" value={place} onChange={(e) => setPlace(e.target.value)}>
            <option value="">Choose…</option>
            {places.map((p) => <option key={placeValue(p)} value={placeValue(p)}>{p.label}</option>)}
          </select>
        </label>
        <label style={{ flex: 1, minWidth: '200px' }}>Note<br />
          <input aria-label="Count note" style={{ width: '100%' }} value={note} onChange={(e) => setNote(e.target.value)} />
        </label>
      </div>
      <div style={{ marginBottom: '12px' }}><ProductSearchPanel onSelect={addItem} /></div>
      {lines.length > 0 && (
        <table style={{ width: '100%', borderCollapse: 'collapse', marginBottom: '12px' }}>
          <thead><tr style={{ textAlign: 'left' }}><th>Item</th><th>Counted (base unit)</th><th /></tr></thead>
          <tbody>
            {lines.map((l) => (
              <tr key={l.productVariantId} style={{ borderTop: '1px solid var(--rs-neutral-200)' }}>
                <td>{l.productName}<br /><small>{l.sku}</small></td>
                <td>
                  <input aria-label={`Counted ${l.sku}`} inputMode="decimal" style={{ width: '90px' }} value={l.counted}
                    onChange={(e) => setLines((prev) => prev.map((x) => x.productVariantId === l.productVariantId ? { ...x, counted: e.target.value } : x))} />
                </td>
                <td><button type="button" className="rms-button" onClick={() => setLines((prev) => prev.filter((x) => x.productVariantId !== l.productVariantId))}>Remove</button></td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      <button type="button" className="rms-button" disabled={busy || lines.length === 0} onClick={() => void submit()}>Send for approval</button>

      <h2 style={{ marginTop: '32px' }}>Counts</h2>
      {counts.length === 0 ? <p>No counts yet.</p> : counts.map((c) => (
        <div key={c.stockCountId} data-testid={`count-${c.countNumber}`} style={{ borderTop: '1px solid var(--rs-neutral-200)', padding: '8px 0' }}>
          <button type="button" style={{ background: 'none', border: 'none', padding: 0, cursor: 'pointer', fontWeight: 600, color: 'var(--rs-neutral-900, #111827)', textAlign: 'left' }}
            onClick={() => setOpen(open === c.stockCountId ? null : c.stockCountId)}>
            {c.countNumber} · {c.placeLabel} · {STATUS_TEXT[c.status]}
          </button>
          <div style={{ fontSize: '12px', color: 'var(--rs-neutral-600)' }}>
            Counted by {c.countedByName ?? '—'} on {new Date(c.submittedAt).toLocaleString('en-IN', { dateStyle: 'medium', timeStyle: 'short' })}
            {c.decidedByName && <> · {c.status.toLowerCase()} by {c.decidedByName}</>}
            {c.decisionNote && <> · {c.decisionNote}</>}
          </div>
          {open === c.stockCountId && (
            <>
              <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '13px', marginTop: '6px' }}>
                <thead><tr style={{ textAlign: 'left' }}><th>Item</th><th style={{ textAlign: 'right' }}>System</th><th style={{ textAlign: 'right' }}>Counted</th><th style={{ textAlign: 'right' }}>Difference</th></tr></thead>
                <tbody>
                  {c.lines.map((l) => (
                    <tr key={l.lineNumber}>
                      <td>{l.productName} ({l.sku})</td>
                      <td style={{ textAlign: 'right' }}>{qty(l.systemQuantity)}</td>
                      <td style={{ textAlign: 'right' }}>{qty(l.countedQuantity)}</td>
                      <td style={{ textAlign: 'right', color: l.difference < 0 ? 'var(--rs-danger)' : undefined }}>{l.difference > 0 ? '+' : ''}{qty(l.difference)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
              {canDecide && c.status === 'Submitted' && (
                <div style={{ display: 'flex', gap: '8px', marginTop: '8px' }}>
                  <button type="button" className="rms-button" disabled={busy} onClick={() => void decide(c, true)}>Approve</button>
                  <button type="button" className="rms-button" disabled={busy} onClick={() => void decide(c, false)}>Reject</button>
                </div>
              )}
            </>
          )}
        </div>
      ))}
    </div>
  );
}
