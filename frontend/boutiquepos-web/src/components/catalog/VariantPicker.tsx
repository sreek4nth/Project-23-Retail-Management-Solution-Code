// W1 slice 5b-2: type to search an item, instead of a list with the whole catalog.
import { useEffect, useState } from 'react';
import { productSearchService } from '../../services/billing/productSearchService';
import type { SellableProductSearchResult } from '../../types/billing';
import SearchLimitNote from '../billing/SearchLimitNote';

export function variantLabel(v: { productName: string; sku: string; size?: string | null; color?: string | null }): string {
  const details = [v.size, v.color].filter(Boolean).join(', ');
  return `${v.productName} — ${v.sku}${details ? ` (${details})` : ''}`;
}

interface Props {
  selectedLabel: string; // empty = nothing chosen yet
  onSelect: (variant: SellableProductSearchResult) => void;
  onClear: () => void;
}

export default function VariantPicker({ selectedLabel, onSelect, onClear }: Props) {
  const [text, setText] = useState('');
  const [results, setResults] = useState<SellableProductSearchResult[] | null>(null); // null = not searched yet
  const [error, setError] = useState('');

  useEffect(() => {
    setResults(null);
    setError('');
    const term = text.trim();
    if (term.length < 2) return;

    let stale = false; // true when the user already typed something else
    const timer = setTimeout(async () => {
      try {
        const { data } = await productSearchService.search(term);
        if (!stale) setResults(data);
      } catch {
        if (!stale) setError('Search failed. Please try again.');
      }
    }, 300);
    return () => {
      stale = true;
      clearTimeout(timer);
    };
  }, [text]);

  if (selectedLabel)
    return (
      <div style={{ display: 'flex', alignItems: 'center', gap: '8px' }}>
        <strong style={{ flex: 1, fontSize: '14px', overflowWrap: 'anywhere' }}>{selectedLabel}</strong>
        <button type="button" className="rms-button" onClick={onClear}>Change</button>
      </div>
    );

  return (
    <div>
      <div className="rms-form">
        <input
          type="search"
          aria-label="Search item"
          placeholder="Type name, code, SKU or barcode"
          value={text}
          onChange={(e) => setText(e.target.value)}
          onKeyDown={(e) => {
            if (e.key === 'Enter') e.preventDefault(); // Enter must not save the page form
          }}
        />
      </div>
      {error && <p className="rms-error" role="alert">{error}</p>}
      {results?.length === 0 && <p className="rms-muted">No active item found.</p>}
      {results && results.length > 0 && (
        <>
          <SearchLimitNote count={results.length} />
          <div style={{ maxHeight: '220px', overflowY: 'auto', border: '1px solid var(--rs-neutral-300)' }}>
            {results.map((v) => (
              <button
                key={v.productVariantId}
                type="button"
                className="rms-button"
                style={{ display: 'block', width: '100%', border: 0, textAlign: 'left' }}
                onClick={() => {
                  setText('');
                  onSelect(v);
                }}
              >
                {variantLabel(v)}
              </button>
            ))}
          </div>
        </>
      )}
    </div>
  );
}