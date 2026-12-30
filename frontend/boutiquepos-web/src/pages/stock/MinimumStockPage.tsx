// W2 slice 8c (NR-15; check W2-03): minimum stock per shop or godown and the reorder list
// ("short by" = how much to buy or move here). Reordering itself stays manual.
import { useEffect, useState } from 'react';
import ProductSearchPanel from '../../components/billing/ProductSearchPanel';
import { getApiError } from '../../api/apiError';
import { parsePlace, placeValue, stockPlacesService } from '../../services/stock/stockPlacesService';
import type { SellableProductSearchResult } from '../../types/billing';
import type { PlaceMinimumRow, StockPlace } from '../../types/stockPlaces';

const qty = (n: number) => n.toLocaleString('en-IN', { maximumFractionDigits: 3 });

export default function MinimumStockPage() {
  const [places, setPlaces] = useState<StockPlace[]>([]);
  const [place, setPlace] = useState('');
  const [belowOnly, setBelowOnly] = useState(false);
  const [rows, setRows] = useState<PlaceMinimumRow[]>([]);
  const [picked, setPicked] = useState<SellableProductSearchResult | null>(null);
  const [minimum, setMinimum] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [message, setMessage] = useState<string | null>(null);

  const load = async (value: string, below: boolean) => {
    const at = parsePlace(value);
    if (!at) return;
    try {
      const { data } = await stockPlacesService.minimums(at.kind, at.locationId, below);
      setRows(data);
    } catch (err) {
      setError(getApiError(err, 'Could not load minimum stock.').message);
    }
  };

  useEffect(() => {
    stockPlacesService.places().then(({ data }) => {
      setPlaces(data);
      const first = data.find((p) => p.isDefault) ?? data[0];
      if (first) { setPlace(placeValue(first)); void load(placeValue(first), false); }
    }).catch((err) => setError(getApiError(err, 'Could not load shops and godowns.').message));
  }, []); // eslint-disable-line react-hooks/exhaustive-deps

  const save = async (variantId: string, value: string) => {
    setError(null); setMessage(null);
    const at = parsePlace(place);
    if (!at) return;
    if (!/^\d+(\.\d{1,3})?$/.test(value.trim())) { setError('Minimum must be 0 or more (0 removes it).'); return; }
    try {
      await stockPlacesService.setMinimum(at.kind, at.locationId, variantId, Number(value));
      setMessage('Minimum saved.');
      setPicked(null); setMinimum('');
      void load(place, belowOnly);
    } catch (err) {
      setError(getApiError(err, 'Could not save the minimum.').message);
    }
  };

  return (
    <div className="ui-page rms-legacy">
      <h1 className="ui-title">Minimum stock</h1>
      <p className="ui-sub">
        Set the lowest quantity you want at each place. "Short by" is how much to buy or move there.
      </p>
      {error && <div role="alert" style={{ color: 'var(--rs-danger)', marginBottom: '12px' }}>{error}</div>}
      {message && <div role="status" style={{ color: 'var(--rs-success, #15803d)', marginBottom: '12px' }}>{message}</div>}
      <div style={{ display: 'flex', gap: '12px', alignItems: 'flex-end', flexWrap: 'wrap', marginBottom: '12px' }}>
        <label>Shop or godown<br />
          <select aria-label="Shop or godown" value={place} onChange={(e) => { setPlace(e.target.value); void load(e.target.value, belowOnly); }}>
            {places.map((p) => <option key={placeValue(p)} value={placeValue(p)}>{p.label}</option>)}
          </select>
        </label>
        <label>
          <input type="checkbox" aria-label="Below minimum only" checked={belowOnly}
            onChange={(e) => { setBelowOnly(e.target.checked); void load(place, e.target.checked); }} /> Below minimum only (reorder list)
        </label>
      </div>

      <div style={{ marginBottom: '12px' }}><ProductSearchPanel onSelect={(i) => { setPicked(i); setMinimum(''); }} /></div>
      {picked && (
        <div style={{ display: 'flex', gap: '8px', alignItems: 'center', marginBottom: '12px' }}>
          <span>{picked.productName} ({picked.sku}) minimum:</span>
          <input aria-label="New minimum" inputMode="decimal" style={{ width: '90px' }} value={minimum} onChange={(e) => setMinimum(e.target.value)} />
          <button type="button" className="rms-button" onClick={() => void save(picked.productVariantId, minimum)}>Save minimum</button>
        </div>
      )}

      {rows.length === 0 ? <p>{belowOnly ? 'Nothing is below its minimum here.' : 'No minimums set here yet.'}</p> : (
        <table className="ui-table">
          <thead>
            <tr style={{ textAlign: 'left' }}>
              <th>Item</th><th className="num">Minimum</th><th className="num">Here</th><th className="num">Short by</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((r) => (
              <tr key={r.productVariantId} data-testid={`min-${r.sku}`}>
                <td>{r.productName}<br /><small>{r.sku}</small></td>
                <td className="num">{qty(r.minimumQuantity)}</td>
                <td className="num">{qty(r.quantityHere)}</td>
                <td className="num" style={{ fontWeight: r.shortBy > 0 ? 600 : undefined, color: r.shortBy > 0 ? 'var(--rs-danger)' : undefined }}>
                  {r.shortBy > 0 ? qty(r.shortBy) : '—'}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </div>
  );
}
