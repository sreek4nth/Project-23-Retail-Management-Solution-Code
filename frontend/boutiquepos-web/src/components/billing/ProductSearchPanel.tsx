import { useEffect, useState, forwardRef, useImperativeHandle, useRef } from 'react';
import { productSearchService } from '../../services/billing/productSearchService';
import type { SellableProductSearchResult } from '../../types/billing';
import SearchLimitNote from './SearchLimitNote';

export interface ProductSearchPanelHandle {
  focus: () => void;
}

interface ProductSearchPanelProps {
  /** Called when the cashier selects a variant to add to the cart (wired up in Module 3.2). */
  onSelect: (item: SellableProductSearchResult) => void;
}

const ProductSearchPanel = forwardRef<ProductSearchPanelHandle, ProductSearchPanelProps>(
  function ProductSearchPanel({ onSelect }, ref) {
    const [searchTerm, setSearchTerm] = useState('');
    const [results, setResults] = useState<SellableProductSearchResult[]>([]);
    const [loading, setLoading] = useState(false);
    const [error, setError] = useState<string | null>(null);
    const inputRef = useRef<HTMLInputElement>(null);

    useImperativeHandle(ref, () => ({
      focus: () => inputRef.current?.focus(),
    }), []);

    useEffect(() => {
      const handle = setTimeout(() => {
        runSearch();
      }, 300); // debounce
      return () => clearTimeout(handle);
      // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [searchTerm]);

    const runSearch = async () => {
      setLoading(true);
      setError(null);
      try {
        const res = await productSearchService.search(searchTerm || undefined);
        setResults(res.data);
      } catch {
        setError('Failed to search products.');
      } finally {
        setLoading(false);
      }
    };

    return (
      <div style={{ display: 'flex', flexDirection: 'column', height: '100%' }}>
        <input
          ref={inputRef}
          type="text"
          placeholder="Search by product name, code, or SKU..."
          value={searchTerm}
          onChange={(e) => setSearchTerm(e.target.value)}
          data-testid="product-search-input"
          style={{
            padding: '10px 12px',
            borderRadius: 'var(--rs-radius)',
            border: '1px solid var(--rs-neutral-300)',
            fontSize: '14px',
            marginBottom: '12px',
            background: 'var(--rs-white)',
            color: 'var(--rs-neutral-900)',
            outline: 'none',
          }}
        />

        {error && <p style={{ color: 'var(--rs-danger)', fontSize: '13px' }}>{error}</p>}
        {loading && <p style={{ color: 'var(--rs-neutral-600)', fontSize: '13px' }}>Searching...</p>}
                {loading && <p style={{ color: 'var(--rs-neutral-600)', fontSize: '13px' }}>Searching...</p>}
        <SearchLimitNote count={results.length} />

        <div style={{ flex: 1, overflowY: 'auto' }}>
          {results.map((item) => (
            <div
              key={item.productVariantId}
              onClick={() => item.quantityAvailable > 0 && onSelect(item)}
              style={{
                padding: '10px 12px',
                borderBottom: '1px solid var(--rs-neutral-300)',
                cursor: item.quantityAvailable > 0 ? 'pointer' : 'not-allowed',
                opacity: item.quantityAvailable > 0 ? 1 : 0.5,
              }}
            >
              <div style={{ fontSize: '14px', fontWeight: 500, color: 'var(--rs-neutral-900)' }}>
                {item.productName} — {item.sku}
                {item.size ? ` (${item.size}${item.color ? `, ${item.color}` : ''})` : ''}
              </div>
              <div style={{ fontSize: '12px', color: 'var(--rs-neutral-600)' }}>
                ₹{item.sellingPrice.toFixed(2)} · {item.quantityAvailable} in stock · {item.categoryName}
              </div>
            </div>
          ))}
          {!loading && results.length === 0 && (
            <p style={{ color: 'var(--rs-neutral-600)', fontSize: '13px', padding: '12px' }}>No products found.</p>
          )}
        </div>
      </div>
    );
  }
);

export default ProductSearchPanel;