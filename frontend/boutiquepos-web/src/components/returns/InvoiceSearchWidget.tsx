import { useState } from 'react';
import apiClient from '../../api/apiClient';
import { returnsService } from '../../services/returns/returnsService';
import type { ReturnableItemsResponse } from '../../types/returns';

interface Props {
  onSaleLoaded: (data: ReturnableItemsResponse) => void;
}

const UUID_REGEX =
  /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export default function InvoiceSearchWidget({ onSaleLoaded }: Props) {
  const [query, setQuery]     = useState('');
  const [loading, setLoading] = useState(false);
  const [error, setError]     = useState<string | null>(null);

  const handleLookup = async () => {
    const trimmed = query.trim();
    if (!trimmed) return;

    setLoading(true);
    setError(null);

    try {
      let data: ReturnableItemsResponse;

      if (UUID_REGEX.test(trimmed)) {
        data = await returnsService.getReturnableItems(trimmed);
      } else {
        // Invoice numbers contain '/' (e.g. INV/26-27/0004), so this is sent
        // as a query parameter, not a route segment - a route segment can't
        // reliably carry an encoded slash through routing.
        const res = await apiClient.get<ReturnableItemsResponse>(
          `/returns/by-invoice-number/items`,
          { params: { invoiceNumber: trimmed } }
        );
        data = res.data;
      }

      onSaleLoaded(data);
    } catch {
      setError(
        'Sale not found. Please check the invoice number (e.g. INV-000023) and try again.'
      );
    } finally {
      setLoading(false);
    }
  };

  return (
    <div style={{
      background: 'var(--rs-white)', borderRadius: 'var(--rs-radius)',
      border: '1px solid var(--rs-neutral-300)', padding: '20px',
    }}>
      <h2 style={{ margin: '0 0 4px', fontSize: '15px', fontWeight: 700, color: 'var(--rs-neutral-900)' }}>
        Find Invoice
      </h2>
      <p style={{ margin: '0 0 14px', fontSize: '12px', color: 'var(--rs-neutral-600)' }}>
        Enter invoice number (e.g. INV-000023) or paste the Sale ID
      </p>

      <div style={{ display: 'flex', gap: '12px' }}>
        <input
          type="text"
          value={query}
          onChange={e => setQuery(e.target.value)}
          onKeyDown={e => e.key === 'Enter' && handleLookup()}
          placeholder="INV-000023 or Sale UUID"
          style={{
            flex: 1, border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)',
            padding: '10px 14px', fontSize: '13px', color: 'var(--rs-neutral-900)',
            background: 'var(--rs-white)', outline: 'none',
          }}
        />
        <button
          onClick={handleLookup}
          disabled={loading || !query.trim()}
          style={{
            padding: '10px 20px', borderRadius: 'var(--rs-radius)', border: 'none',
            background: loading || !query.trim() ? 'var(--rs-neutral-300)' : 'var(--rs-primary)',
            color: 'var(--rs-white)', fontSize: '13px', fontWeight: 600,
            cursor: loading || !query.trim() ? 'not-allowed' : 'pointer',
          }}
        >
          {loading ? 'Loading…' : 'Load'}
        </button>
      </div>

      {error && (
        <p style={{
          marginTop: '12px', fontSize: '13px', color: 'var(--rs-danger)',
          background: 'var(--rs-danger-bg)', border: '1px solid var(--rs-danger)',
          borderRadius: 'var(--rs-radius)', padding: '10px 14px',
        }}>
          {error}
        </p>
      )}
    </div>
  );
}