// src/pages/inventory/InventoryLedgerPage.tsx
// Phase 10 UI/UX: colors switched to design tokens.
// Phase 10.1 Responsive Review: table wrapped in horizontal-scroll container,
// Product/SKU column and headers set to nowrap so content doesn't wrap onto
// multiple lines at narrow (tablet-portrait) widths. Logic unchanged.

import { useEffect, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { inventoryService } from '../../services/inventory/inventoryService';
import type { LedgerEntry } from '../../types/inventory';

// W3 slice 3 (GAP-W2-018): show the movement type the server stored, not "Adjustment" for all.
const MOVEMENT_LABELS: Record<string, string> = {
  StockEntry: 'Stock entry',
  Adjustment: 'Adjustment',
  Sale: 'Sale',
  SaleReturn: 'Sale return',
  Exchange: 'Exchange',
  GoodsReceipt: 'Goods receipt',
  PurchaseReturn: 'Purchase return',
  DamagedStock: 'Damaged',
  WriteOff: 'Write-off',
  Reinstatement: 'Reinstated',
  SaleVoid: 'Sale cancelled',
};
export const movementLabel = (type: string) => MOVEMENT_LABELS[type] ?? type;
const isStockIn = (type: string) => ['StockEntry', 'GoodsReceipt', 'SaleReturn', 'Reinstatement', 'SaleVoid'].includes(type);

export default function InventoryLedgerPage() {
  const navigate = useNavigate();
  const [entries, setEntries] = useState<LedgerEntry[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [fromDate, setFromDate] = useState('');
  const [toDate, setToDate] = useState('');

  const fetchLedger = async () => {
    setLoading(true);
    setError(null);
    try {
      const data = await inventoryService.getLedger({ fromDate: fromDate || undefined, toDate: toDate || undefined });
      setEntries(data);
    } catch {
      setError('Failed to load ledger.');
    } finally {
      setLoading(false);
    }
  };

  useEffect(() => { fetchLedger(); }, []);

  const inputStyle: React.CSSProperties = {
    padding: '7px 12px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)',
    fontSize: '14px', outline: 'none', background: 'var(--rs-white)', color: 'var(--rs-neutral-900)',
  };

  const thStyle: React.CSSProperties = {
    padding: '12px 16px', fontWeight: 600, color: 'var(--rs-neutral-600)', fontSize: '12px', whiteSpace: 'nowrap',
  };

  return (
    <div style={{ padding: '32px', maxWidth: '1100px' }}>
      <button onClick={() => navigate('/inventory')} style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', background: 'none', border: 'none', cursor: 'pointer', padding: 0, marginBottom: '16px' }}>← Back to inventory</button>
      <h2 style={{ fontSize: '22px', fontWeight: '600', color: 'var(--rs-neutral-900)', margin: '0 0 24px 0' }}>Inventory Ledger</h2>

      {/* Filters */}
      <div style={{ background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: '16px', display: 'flex', gap: '16px', alignItems: 'flex-end', marginBottom: '16px', flexWrap: 'wrap' }}>
        <div>
          <label style={{ display: 'block', fontSize: '12px', fontWeight: '500', color: 'var(--rs-neutral-600)', marginBottom: '4px' }}>From date</label>
          <input type="date" value={fromDate} onChange={e => setFromDate(e.target.value)} style={inputStyle} />
        </div>
        <div>
          <label style={{ display: 'block', fontSize: '12px', fontWeight: '500', color: 'var(--rs-neutral-600)', marginBottom: '4px' }}>To date</label>
          <input type="date" value={toDate} onChange={e => setToDate(e.target.value)} style={inputStyle} />
        </div>
        <button onClick={fetchLedger} style={{ padding: '7px 16px', background: 'var(--rs-primary)', color: 'var(--rs-white)', border: 'none', borderRadius: 'var(--rs-radius)', fontSize: '14px', cursor: 'pointer' }}>Apply</button>
        {(fromDate || toDate) && (
          <button onClick={() => { setFromDate(''); setToDate(''); }} style={{ padding: '7px 16px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', background: 'var(--rs-white)', color: 'var(--rs-neutral-600)', fontSize: '14px', cursor: 'pointer' }}>Clear</button>
        )}
      </div>

      {error && <div style={{ background: 'var(--rs-danger-bg)', border: '1px solid var(--rs-danger)', borderRadius: 'var(--rs-radius)', padding: '12px 16px', color: 'var(--rs-danger)', marginBottom: '16px' }}>{error}</div>}

      {loading ? (
        <p style={{ color: 'var(--rs-neutral-600)' }}>Loading ledger...</p>
      ) : entries.length === 0 ? (
        <div style={{ textAlign: 'center', padding: '48px 0', color: 'var(--rs-neutral-600)' }}>
          <p style={{ fontSize: '16px', margin: '0 0 8px 0' }}>No ledger entries found</p>
          <p style={{ fontSize: '13px' }}>Stock movements will appear here after entries or adjustments.</p>
        </div>
      ) : (
        <div style={{ background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', overflow: 'hidden' }}>
          {/* Scrolls horizontally on narrow viewports instead of wrapping columns */}
          <div style={{ overflowX: 'auto' }}>
            <table style={{ width: '100%', minWidth: '820px', borderCollapse: 'collapse', fontSize: '14px' }}>
              <thead>
                <tr style={{ background: 'var(--rs-neutral-100)', borderBottom: '1px solid var(--rs-neutral-300)' }}>
                  {['Date & Time', 'Product / SKU', 'Type', 'Before', 'Change', 'After', 'Reason'].map((h, i) => (
                    <th key={h} style={{ ...thStyle, textAlign: i >= 3 && i <= 5 ? 'right' : 'left' }}>{h}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {entries.map(entry => (
                  <tr key={entry.ledgerId} style={{ borderBottom: '1px solid var(--rs-neutral-300)' }}>
                    <td style={{ padding: '12px 16px', color: 'var(--rs-neutral-600)', fontSize: '12px', whiteSpace: 'nowrap' }}>
                      {new Date(entry.occurredAt).toLocaleString('en-IN', { day: '2-digit', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' })}
                    </td>
                    <td style={{ padding: '12px 16px', whiteSpace: 'nowrap' }}>
                      <p style={{ fontWeight: '500', color: 'var(--rs-neutral-900)', margin: 0 }}>{entry.productName}</p>
                      <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', margin: 0 }}>{entry.sku}</p>
                    </td>
                    <td style={{ padding: '12px 16px', whiteSpace: 'nowrap' }}>
                      <span style={{ display: 'inline-block', padding: '2px 10px', borderRadius: '12px', fontSize: '12px', fontWeight: '500', background: isStockIn(entry.movementType) ? 'var(--rs-primary-tint)' : 'var(--rs-warning-bg)', color: isStockIn(entry.movementType) ? 'var(--rs-primary)' : 'var(--rs-warning)' }}>
                        {movementLabel(entry.movementType)}
                      </span>
                    </td>
                    <td style={{ padding: '12px 16px', textAlign: 'right', color: 'var(--rs-neutral-600)', whiteSpace: 'nowrap' }}>{entry.quantityBefore}</td>
                    <td style={{ padding: '12px 16px', textAlign: 'right', fontWeight: '600', whiteSpace: 'nowrap', color: entry.quantityChange > 0 ? 'var(--rs-success)' : 'var(--rs-danger)' }}>
                      {entry.quantityChange > 0 ? '+' : ''}{entry.quantityChange}
                    </td>
                    <td style={{ padding: '12px 16px', textAlign: 'right', fontWeight: '600', color: 'var(--rs-neutral-900)', whiteSpace: 'nowrap' }}>{entry.quantityAfter}</td>
                    <td style={{ padding: '12px 16px', color: 'var(--rs-neutral-600)', maxWidth: '200px', overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }} title={entry.reason}>{entry.reason}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <div style={{ padding: '12px 16px', borderTop: '1px solid var(--rs-neutral-300)', fontSize: '12px', color: 'var(--rs-neutral-600)' }}>{entries.length} entries</div>
        </div>
      )}
    </div>
  );
}