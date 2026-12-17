// src/components/returns/ExchangeProductPicker.tsx
// Phase 5 — Picks a replacement product variant for an exchange.
// Reuses the existing sellable-product search (/product-search) used by the
// POS billing screen's ProductSearchPanel, via productSearchService.search().
//
// A03 fix (2026-12-03): this component previously called a non-existent
// endpoint ('/products/variants/search'). The backend's SPA fallback
// (Program.cs: app.MapFallbackToFile) silently answered that unmatched
// route with HTTP 200 + index.html instead of a 404. That HTML string was
// stored in `results`, and `results.map()` then threw during render; with
// no React ErrorBoundary anywhere in the app, the uncaught exception
// unmounted the entire page. This fix (1) calls the real, working
// '/product-search' endpoint via the existing productSearchService, and
// (2) defensively validates the response shape before it ever reaches
// component state, so a misrouted/malformed response can never crash
// rendering again.
//
// A03 GST-reconciliation fix (2026-12-03): the "Qty to issue / Total"
// preview below the selected variant is now GST-inclusive, via the same
// calculateSale() utility ProcessExchangePage uses for its own difference
// summary, so the two previews never disagree.

import { useState, useCallback } from 'react';
import { productSearchService } from '../../services/billing/productSearchService';
import { calculateSale } from '../../services/billing/saleCalculator';
import SearchLimitNote from '../billing/SearchLimitNote';
import type { SellableProductSearchResult } from '../../types/billing';

type VariantResult = SellableProductSearchResult;

interface Props {
  selectedVariantId: string;
  selectedVariantSku: string;
  selectedVariantName: string;
  selectedVariantPrice: number;
  selectedVariantGstRate: number;
  selectedVariantIsTaxInclusive: boolean;
  onVariantSelected: (variant: VariantResult) => void;
  replacementQuantity: number;
  onQuantityChange: (qty: number) => void;
}

function formatMoney(n: number) {
  return `₹${n.toLocaleString('en-IN', { minimumFractionDigits: 2 })}`;
}

/**
 * Defends against a misrouted or malformed API response (e.g. an HTML
 * document returned by the backend's SPA fallback for an unmatched route)
 * so a non-array payload can never reach component state and crash
 * rendering. Exported so this guard can be unit-tested directly.
 */
export function parseVariantSearchResponse(data: unknown): VariantResult[] {
  return Array.isArray(data) ? data : [];
}

/**
 * Only an active, in-stock variant is a valid replacement for an exchange.
 * Exported so selection-eligibility can be unit-tested directly.
 */
export function isSelectableVariant(variant: VariantResult): boolean {
  return variant.quantityAvailable > 0;
}

export default function ExchangeProductPicker({
  selectedVariantId, selectedVariantSku, selectedVariantName, selectedVariantPrice,
  selectedVariantGstRate, selectedVariantIsTaxInclusive,
  onVariantSelected, replacementQuantity, onQuantityChange,
}: Props) {
  const [searchTerm, setSearchTerm]   = useState('');
  const [results, setResults]         = useState<VariantResult[]>([]);
  const [searching, setSearching]     = useState(false);
  const [searchError, setSearchError] = useState<string | null>(null);

  const handleSearch = useCallback(async (term: string) => {
    setSearchTerm(term);
    if (term.trim().length < 2) { setResults([]); setSearchError(null); return; }

    setSearching(true);
    setSearchError(null);
    try {
      const res = await productSearchService.search(term.trim());
      setResults(parseVariantSearchResponse(res.data));
    } catch {
      setResults([]);
      setSearchError('Failed to search products.');
    } finally {
      setSearching(false);
    }
  }, []);

  const handleSelect = (variant: VariantResult) => {
    if (!isSelectableVariant(variant)) return;
    onVariantSelected(variant);
    setSearchTerm('');
    setResults([]);
  };

  // A03 GST-reconciliation fix: GST-inclusive preview total for the selected
  // variant, mirroring the backend SaleCalculator via calculateSale(), so this
  // agrees with ProcessExchangePage's own difference summary.
  const previewTotal = selectedVariantId
    ? calculateSale([{
        productVariantId: selectedVariantId,
        quantity: replacementQuantity,
        unitPrice: selectedVariantPrice,
        gstRate: selectedVariantGstRate,
        taxInclusive: selectedVariantIsTaxInclusive,
      }]).grandTotal
    : 0;

  const qtyBtnStyle: React.CSSProperties = {
    width: '28px', height: '28px', borderRadius: '6px', border: '1px solid var(--rs-primary)',
    background: 'var(--rs-white)', color: 'var(--rs-primary)', fontSize: '15px',
    lineHeight: 1, cursor: 'pointer',
  };

  return (
    <div style={{
      background: 'var(--rs-white)', borderRadius: 'var(--rs-radius)', border: '1px solid var(--rs-neutral-300)',
      padding: '24px', display: 'flex', flexDirection: 'column', gap: '18px',
    }}>
      <h2 style={{ margin: 0, fontSize: '15px', fontWeight: 700, color: 'var(--rs-neutral-900)' }}>
        Replacement Item
      </h2>

      {/* Selected variant display */}
      {selectedVariantId ? (
        <div style={{ background: 'var(--rs-primary-tint)', border: '1px solid var(--rs-primary)', borderRadius: 'var(--rs-radius)', padding: '14px 16px' }}>
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'flex-start' }}>
            <div>
              <p style={{ margin: 0, fontSize: '13px', fontWeight: 700, color: 'var(--rs-primary)' }}>{selectedVariantName}</p>
              <p style={{ margin: '2px 0 0', fontSize: '11px', color: 'var(--rs-primary)' }}>SKU: {selectedVariantSku}</p>
            </div>
            <p style={{ margin: 0, fontSize: '14px', fontWeight: 700, color: 'var(--rs-primary)' }}>{formatMoney(selectedVariantPrice)}</p>
          </div>

          {/* Quantity for replacement */}
          <div style={{ marginTop: '12px', display: 'flex', alignItems: 'center', gap: '8px' }}>
            <label style={{ fontSize: '12px', fontWeight: 600, color: 'var(--rs-primary)' }}>Qty to issue:</label>
            <div style={{ display: 'flex', alignItems: 'center', gap: '4px' }}>
              <button onClick={() => onQuantityChange(Math.max(1, replacementQuantity - 1))} style={qtyBtnStyle}>−</button>
              <input
                type="number"
                value={replacementQuantity}
                min={1}
                onChange={e => onQuantityChange(Math.max(1, Number(e.target.value)))}
                style={{
                  width: '48px', textAlign: 'center', border: '1px solid var(--rs-primary)',
                  borderRadius: '6px', fontSize: '13px', padding: '4px', color: 'var(--rs-primary)',
                  background: 'var(--rs-white)', outline: 'none',
                }}
              />
              <button onClick={() => onQuantityChange(replacementQuantity + 1)} style={qtyBtnStyle}>+</button>
            </div>
            <p style={{ fontSize: '11px', color: 'var(--rs-primary)', marginLeft: 'auto' }}>
              Total (incl. GST): {formatMoney(previewTotal)}
            </p>
          </div>

          <button
            onClick={() => onVariantSelected({
              productVariantId: '', productId: '', productName: '', productCode: '',
              sku: '', categoryName: '', sellingPrice: 0, gstRate: 0,
              quantityAvailable: 0, isTaxInclusive: false,
            })}
            style={{ marginTop: '10px', fontSize: '11px', color: 'var(--rs-primary)', textDecoration: 'underline', background: 'none', border: 'none', cursor: 'pointer', padding: 0 }}
          >
            Change replacement item
          </button>
        </div>
      ) : (
        <>
          {/* Search input */}
          <div style={{ position: 'relative' }}>
            <input
              type="text"
              value={searchTerm}
              onChange={e => handleSearch(e.target.value)}
              placeholder="Search by product name or SKU…"
              style={{
                width: '100%', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)',
                padding: '10px 14px', fontSize: '13px', color: 'var(--rs-neutral-900)', outline: 'none', boxSizing: 'border-box',
                background: 'var(--rs-white)',
              }}
            />
            {searching && (
              <span style={{ position: 'absolute', right: '12px', top: '50%', transform: 'translateY(-50%)', fontSize: '11px', color: 'var(--rs-neutral-600)' }}>
                Searching…
              </span>
            )}
          </div>

          {/* Search error */}
          {searchError && !searching && (
            <p style={{ fontSize: '13px', color: 'var(--rs-danger)', textAlign: 'center', padding: '8px 0' }}>
              {searchError}
            </p>
          )}

          {/* Results */}
          {!searchError && results.length > 0 && (
            <div style={{ border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', maxHeight: '224px', overflowY: 'auto' }}>
              {results.map((v, index) => (
                <button
                  key={v.productVariantId}
                  onClick={() => handleSelect(v)}
                  disabled={!isSelectableVariant(v)}
                  style={{
                    width: '100%', textAlign: 'left', padding: '12px 16px', background: 'none', border: 'none',
                    borderBottom: index < results.length - 1 ? '1px solid var(--rs-neutral-300)' : 'none',
                    cursor: isSelectableVariant(v) ? 'pointer' : 'not-allowed',
                    opacity: isSelectableVariant(v) ? 1 : 0.6,
                  }}
                >
                  <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                    <div>
                      <p style={{ margin: 0, fontSize: '13px', fontWeight: 600, color: 'var(--rs-neutral-900)' }}>{v.productName}</p>
                      <p style={{ margin: '2px 0 0', fontSize: '11px', color: 'var(--rs-neutral-600)' }}>
                        {v.sku}
                        {v.size  && <span style={{ marginLeft: '8px' }}>/ {v.size}</span>}
                        {v.color && <span style={{ marginLeft: '8px' }}>/ {v.color}</span>}
                        <span style={{ marginLeft: '8px', color: v.quantityAvailable <= 0 ? 'var(--rs-danger)' : 'var(--rs-success)' }}>
                          Stock: {v.quantityAvailable}
                        </span>
                      </p>
                    </div>
                    <p style={{ margin: 0, fontSize: '13px', fontWeight: 700, color: 'var(--rs-neutral-900)' }}>{formatMoney(v.sellingPrice)}</p>
                  </div>
                  {v.quantityAvailable <= 0 && (
                    <p style={{ margin: '4px 0 0', fontSize: '11px', color: 'var(--rs-danger)' }}>Out of stock — cannot use for exchange</p>
                  )}
                </button>
              ))}
            </div>
          )}
 <SearchLimitNote count={results.length} />
          {!searchError && searchTerm.length >= 2 && !searching && results.length === 0 && (
            <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', textAlign: 'center', padding: '8px 0' }}>
              No matching variants found.
            </p>
          )}
        </>
      )}
    </div>
  );
}
