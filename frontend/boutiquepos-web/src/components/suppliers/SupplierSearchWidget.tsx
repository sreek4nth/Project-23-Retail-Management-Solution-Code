import Icon from '../ui/Icon';
// src/components/suppliers/SupplierSearchWidget.tsx
// Phase 8 — Reusable supplier search, used in Stock Entry supplier picker.
// Phase 10 UI/UX: colors switched to design tokens. Logic unchanged.

import { useState } from 'react';
import { supplierService } from '../../services/supplier/supplierService';
import type { SupplierListItem } from '../../types/supplier';

interface SupplierSearchWidgetProps {
  onSelect: (supplier: SupplierListItem) => void;
  placeholder?: string;
}

export function SupplierSearchWidget({ onSelect, placeholder = 'Search supplier by name or phone…' }: SupplierSearchWidgetProps) {
  const [query, setQuery]     = useState('');
  const [results, setResults] = useState<SupplierListItem[]>([]);
  const [loading, setLoading] = useState(false);
  const [open, setOpen]       = useState(false);

  const search = async (value: string) => {
    setQuery(value);
    if (value.trim().length < 2) {
      setResults([]);
      setOpen(false);
      return;
    }
    setLoading(true);
    try {
      const data = await supplierService.getAll({ name: value, isActive: true });
      setResults(data.slice(0, 8));
      setOpen(true);
    } catch {
      setResults([]);
    } finally {
      setLoading(false);
    }
  };

  const handleSelect = (supplier: SupplierListItem) => {
    setQuery(supplier.name);
    setOpen(false);
    onSelect(supplier);
  };

  return (
    <div style={{ position: 'relative' }}>
      <div style={{ position: 'relative' }}>
        <input
          type="text"
          value={query}
          onChange={e => search(e.target.value)}
          onFocus={() => results.length > 0 && setOpen(true)}
          onBlur={() => setTimeout(() => setOpen(false), 150)}
          placeholder={placeholder}
          style={{
            width: '100%',
            padding: '8px 12px 8px 36px',
            borderRadius: 'var(--rs-radius)',
            border: '1px solid var(--rs-neutral-300)',
            fontSize: '14px',
            boxSizing: 'border-box',
            outline: 'none',
            background: 'var(--rs-white)',
            color: 'var(--rs-neutral-900)',
          }}
        />
        <span aria-hidden="true" style={{ position: 'absolute', left: '10px', top: '50%', transform: 'translateY(-50%)', color: 'var(--rs-neutral-600)', display: 'flex', pointerEvents: 'none' }}>
          <Icon name="search" size={16} />
        </span>
        {loading && (
          <span style={{ position: 'absolute', right: '10px', top: '50%', transform: 'translateY(-50%)', color: 'var(--rs-neutral-600)', fontSize: '12px' }}>
            …
          </span>
        )}
      </div>

      {open && results.length > 0 && (
        <div style={{
          position: 'absolute',
          zIndex: 50,
          top: '100%',
          left: 0,
          right: 0,
          marginTop: '4px',
          background: 'var(--rs-white)',
          border: '1px solid var(--rs-neutral-300)',
          borderRadius: 'var(--rs-radius)',
          boxShadow: '0 4px 12px rgba(0,0,0,0.08)',
          overflow: 'hidden',
        }}>
          {results.map(s => (
            <button
              key={s.supplierId}
              type="button"
              onMouseDown={() => handleSelect(s)}
              style={{
                display: 'block',
                width: '100%',
                textAlign: 'left',
                padding: '10px 14px',
                border: 'none',
                borderBottom: '1px solid var(--rs-neutral-300)',
                background: 'transparent',
                cursor: 'pointer',
                fontSize: '14px',
              }}
            >
              <span style={{ fontWeight: '500', color: 'var(--rs-neutral-900)' }}>{s.name}</span>
              <span style={{ color: 'var(--rs-neutral-600)', fontSize: '12px', marginLeft: '8px' }}>{s.supplierCode}</span>
              {s.phone && <span style={{ color: 'var(--rs-neutral-600)', fontSize: '12px', display: 'block' }}>{s.phone}</span>}
            </button>
          ))}
        </div>
      )}
    </div>
  );
}