// W2 slice 8a (NR-14; check W2-03): stock at one shop or godown, next to the company total.
import { useEffect, useState } from 'react';
import { getApiError } from '../../api/apiError';
import { parsePlace, placeValue, stockPlacesService } from '../../services/stock/stockPlacesService';
import type { StockAtPlace, StockPlace } from '../../types/stockPlaces';

const qty = (n: number) => n.toLocaleString('en-IN', { maximumFractionDigits: 3 });

const NO_BRAND = '__none__';

export default function StockByPlacePage() {
  const [places, setPlaces] = useState<StockPlace[]>([]);
  const [selected, setSelected] = useState('');
  // W4 slice 9a (F-06): a link (from the exception list) may name the place and the item.
  const [linked] = useState(() => new URLSearchParams(window.location.search));
  const [search, setSearch] = useState(linked.get('q') ?? '');
  const [data, setData] = useState<StockAtPlace | null>(null);
  // ENH-31b: category and brand filter, applied on the server (the list is paged). NO_BRAND = without a brand.
  const [categoryId, setCategoryId] = useState('');
  const [brandId, setBrandId] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);

  const load = async (value: string, page: number, term: string, cat = categoryId, brand = brandId) => {
    const place = parsePlace(value);
    if (!place) return;
    setLoading(true);
    setError(null);
    try {
      const { data: result } = await stockPlacesService.stockAt(place.kind, place.locationId, {
        search: term || undefined,
        categoryId: cat || undefined,
        brandId: brand && brand !== NO_BRAND ? brand : undefined,
        noBrand: brand === NO_BRAND ? true : undefined,
        page, pageSize: 50,
      });
      setData(result);
    } catch (err) {
      setError(getApiError(err, 'Could not load stock.').message);
    } finally {
      setLoading(false);
    }
  };

  useEffect(() => {
    stockPlacesService.places()
      .then(({ data: list }) => {
        setPlaces(list);
        const wanted = list.find((p) => placeValue(p) === linked.get('place'));
        const first = wanted ?? list.find((p) => p.isDefault) ?? list[0];
        if (first) {
          setSelected(placeValue(first));
          void load(placeValue(first), 1, wanted ? (linked.get('q') ?? '') : '');
        }
      })
      .catch((err) => setError(getApiError(err, 'Could not load shops and godowns.').message));
  }, []); // eslint-disable-line react-hooks/exhaustive-deps

  const pages = data ? Math.max(1, Math.ceil(data.totalCount / data.pageSize)) : 1;

  return (
    <div className="ui-page rms-legacy">
      <h1 className="ui-title">Stock by place</h1>
      <p className="ui-sub">
        Stock at each shop and godown. Items not moved since shops were set up are shown at the main place (marked "main").
      </p>
      {places.length === 0 && !error && <p>No shops yet. Stock is kept for the whole business.</p>}
      {places.length > 0 && (
        <form onSubmit={(e) => { e.preventDefault(); void load(selected, 1, search.trim()); }}
          style={{ display: 'flex', gap: '10px', flexWrap: 'wrap', alignItems: 'flex-end', marginBottom: '16px' }}>
          <label>Shop or godown<br />
            <select aria-label="Shop or godown" value={selected}
              onChange={(e) => { setSelected(e.target.value); void load(e.target.value, 1, search.trim()); }}>
              {places.map((p) => <option key={placeValue(p)} value={placeValue(p)}>{p.label}{p.isDefault ? ' (main)' : ''}</option>)}
            </select>
          </label>
          <label style={{ flex: 1, minWidth: '200px' }}>Item name or SKU<br />
            <input aria-label="Item name or SKU" style={{ width: '100%' }} value={search} onChange={(e) => setSearch(e.target.value)} />
          </label>
          <label>Category<br />
            <select aria-label="Category" data-testid="place-filter-category" value={categoryId}
              onChange={(e) => { setCategoryId(e.target.value); void load(selected, 1, search.trim(), e.target.value, brandId); }}>
              <option value="">All categories</option>
              {(data?.categories ?? []).map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}
            </select>
          </label>
          <label>Brand<br />
            <select aria-label="Brand" data-testid="place-filter-brand" value={brandId}
              onChange={(e) => { setBrandId(e.target.value); void load(selected, 1, search.trim(), categoryId, e.target.value); }}>
              <option value="">All brands</option>
              {(data?.brands ?? []).map((b) => <option key={b.id} value={b.id}>{b.name}</option>)}
              {data?.hasItemsWithoutBrand && <option value={NO_BRAND}>No brand</option>}
            </select>
          </label>
          <button type="submit" className="rms-button">Show</button>
          {(categoryId || brandId) && (
            <button type="button" className="rms-button"
              onClick={() => { setCategoryId(''); setBrandId(''); void load(selected, 1, search.trim(), '', ''); }}>
              Clear filters
            </button>
          )}
        </form>
      )}
      {error && <div role="alert" style={{ color: 'var(--rs-danger)', marginBottom: '12px' }}>{error}</div>}
      {loading && <p>Loading…</p>}
      {data && !loading && (
        <>
          <table className="ui-table">
            <thead>
              <tr style={{ textAlign: 'left' }}>
                <th>Item</th><th>SKU</th><th>Category</th><th>Brand</th>
                <th style={{ textAlign: 'right', paddingRight: '24px' }}>Here</th>
                <th className="num">Whole business</th>
              </tr>
            </thead>
            <tbody>
              {data.items.map((r) => (
                <tr key={r.productVariantId} data-testid={`place-row-${r.sku}`}>
                  <td>{r.productName}</td>
                  <td>{r.sku}</td>
                  <td>{r.categoryName ?? ''}</td>
                  <td>{r.brandName ?? <span className="rms-muted">No brand</span>}</td>
                  <td className="num" style={{ paddingRight: '24px', color: r.quantityHere < 0 ? 'var(--rs-danger)' : undefined }}>
                    {qty(r.quantityHere)}
                  </td>
                  <td className="num">{qty(r.companyQuantity)}</td>
                </tr>
              ))}
            </tbody>
          </table>
          {data.items.length === 0 && (
            <p data-testid="place-empty" style={{ fontSize: '13px', color: 'var(--rs-neutral-600)' }}>
              No items found{search.trim() ? ` for "${search.trim()}"` : ''}{categoryId || brandId ? ' with this category or brand' : ''} at this place. Check the name or SKU.
            </p>
          )}
          {data.items.some((r) => r.quantityHere < 0) && (
            <p style={{ fontSize: '12px', color: 'var(--rs-danger)' }}>
              Red: more was sold here than was moved here. Move stock to this shop with a stock transfer.
            </p>
          )}
          <div style={{ display: 'flex', gap: '8px', alignItems: 'center', marginTop: '12px' }}>
            <button type="button" className="rms-button" disabled={data.page <= 1} onClick={() => void load(selected, data.page - 1, search.trim())}>Previous</button>
            <span>Page {data.page} of {pages}</span>
            <button type="button" className="rms-button" disabled={data.page >= pages} onClick={() => void load(selected, data.page + 1, search.trim())}>Next</button>
          </div>
        </>
      )}
    </div>
  );
}
