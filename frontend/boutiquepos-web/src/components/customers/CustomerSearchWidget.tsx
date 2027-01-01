import { useEffect, useRef, useState } from 'react';
import { customerService } from '../../services/customer/customerService';
import type { Customer } from '../../types/customer';

interface CustomerSearchWidgetProps {
  onSelect: (customer: Customer) => void;
  placeholder?: string;
  /** ENH-03 / REQ-01: when set and nothing matches, the widget offers the typed text as a new customer. Other pages leave it out. */
  onCreateNew?: (searchTerm: string) => void;
  /** ENH-03: tells the parent what is typed (the counter's "New customer" button in the window head uses it). */
  onSearchTermChange?: (searchTerm: string) => void;
}

export function CustomerSearchWidget({
  onSelect,
  placeholder = 'Search by name or mobile number...',
  onCreateNew,
  onSearchTermChange,
}: CustomerSearchWidgetProps) {
  const [searchTerm, setSearchTerm] = useState('');
  const [results, setResults] = useState<Customer[]>([]);
  const [loading, setLoading] = useState(false);
  const [open, setOpen] = useState(false);
  const wrapperRef = useRef<HTMLDivElement>(null);

  // Debounce search
  useEffect(() => {
    if (!searchTerm.trim()) {
      setResults([]);
      setOpen(false);
      return;
    }
    const timer = setTimeout(async () => {
      setLoading(true);
      try {
        const res = await customerService.getAll(searchTerm, true);
        setResults(res.data.slice(0, 8)); // cap at 8 for dropdown
        setOpen(true);
      } catch {
        setResults([]);
      } finally {
        setLoading(false);
      }
    }, 300);
    return () => clearTimeout(timer);
  }, [searchTerm]);

  // Close on outside click
  useEffect(() => {
    const handler = (e: MouseEvent) => {
      if (wrapperRef.current && !wrapperRef.current.contains(e.target as Node)) {
        setOpen(false);
      }
    };
    document.addEventListener('mousedown', handler);
    return () => document.removeEventListener('mousedown', handler);
  }, []);

  const handleSelect = (customer: Customer) => {
    onSelect(customer);
    setSearchTerm('');
    setOpen(false);
    setResults([]);
  };

  return (
    <div ref={wrapperRef} style={{ position: 'relative' }}>
      <input
        type="text"
        value={searchTerm}
        onChange={(e) => { setSearchTerm(e.target.value); onSearchTermChange?.(e.target.value); }}
        placeholder={placeholder}
        style={{
          width: '100%',
          padding: '9px 12px',
          borderRadius: 'var(--rs-radius)',
          border: '1px solid var(--rs-neutral-300)',
          fontSize: '14px',
          color: 'var(--rs-neutral-900)',
          background: 'var(--rs-white)',
          boxSizing: 'border-box',
          outline: 'none',
        }}
      />
      {loading && (
        <span style={{
          position: 'absolute', right: '12px', top: '50%',
          transform: 'translateY(-50%)', fontSize: '12px', color: 'var(--rs-neutral-600)',
        }}>
          Searching...
        </span>
      )}
      {open && results.length > 0 && (
        <div style={{
          position: 'absolute',
          top: '100%',
          left: 0,
          right: 0,
          zIndex: 100,
          background: 'var(--rs-white)',
          border: '1px solid var(--rs-neutral-300)',
          borderRadius: 'var(--rs-radius)',
          boxShadow: '0 4px 12px rgba(0,0,0,0.1)',
          marginTop: '4px',
          maxHeight: '280px',
          overflowY: 'auto',
        }}>
          {results.map((c) => (
            <div
              key={c.id}
              onMouseDown={() => handleSelect(c)}
              style={{
                padding: '10px 14px',
                cursor: 'pointer',
                borderBottom: '1px solid var(--rs-neutral-300)',
                display: 'flex',
                justifyContent: 'space-between',
                alignItems: 'center',
              }}
              onMouseEnter={(e) => (e.currentTarget.style.background = 'var(--rs-neutral-100)')}
              onMouseLeave={(e) => (e.currentTarget.style.background = 'var(--rs-white)')}
            >
              <div>
                <div style={{ fontSize: '14px', fontWeight: 500, color: 'var(--rs-neutral-900)' }}>{c.name}</div>
                <div style={{ fontSize: '12px', color: 'var(--rs-neutral-600)' }}>{c.mobileNumber}</div>
              </div>
              {c.totalPurchases > 0 && (
                <span style={{
                  fontSize: '11px',
                  background: 'var(--rs-primary-tint)',
                  color: 'var(--rs-primary)',
                  padding: '2px 8px',
                  borderRadius: '12px',
                  fontWeight: 500,
                }}>
                  {c.totalPurchases} purchase{c.totalPurchases !== 1 ? 's' : ''}
                </span>
              )}
            </div>
          ))}
        </div>
      )}
      {open && !loading && results.length === 0 && searchTerm.trim() && (
        <div style={{
          position: 'absolute', top: '100%', left: 0, right: 0, zIndex: 100,
          background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)',
          padding: '12px 14px', fontSize: '13px', color: 'var(--rs-neutral-600)',
          marginTop: '4px', boxShadow: '0 4px 12px rgba(0,0,0,0.1)',
        }}>
          No customers found for "{searchTerm}"
          {onCreateNew && (
            <div style={{ marginTop: '8px' }}>
              <button type="button" className="ui-button is-primary" data-testid="customer-add-typed"
                onMouseDown={(e) => e.preventDefault()} onClick={() => onCreateNew(searchTerm.trim())}>
                Add "{searchTerm.trim()}" as a new customer
              </button>
            </div>
          )}
        </div>
      )}
    </div>
  );
}