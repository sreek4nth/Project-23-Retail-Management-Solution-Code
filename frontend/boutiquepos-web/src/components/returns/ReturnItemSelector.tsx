// src/components/returns/ReturnItemSelector.tsx
// Phase 5 — Displays returnable items with quantity spinners.
// Enforces returnableQuantity ceiling. Passes selected items up to parent.

import type { ReturnableItem, ReturnItemInput, ReturnQuote } from '../../types/returns';
import { lineRefund } from './returnRefund';
import { inUnit, unitStep } from '../../services/units/unitCount';



interface Props {
  items: ReturnableItem[];
  selected: ReturnItemInput[];
  onChange: (updated: ReturnItemInput[]) => void;
  quote?: ReturnQuote | null;
  // C4 final run (D.4): show the per-line condition choice (Process Return only;
  // an exchange's returned goods always go back to sellable stock).
  showDisposition?: boolean;
}

function formatMoney(amount: number) {
  return `₹${amount.toLocaleString('en-IN', { minimumFractionDigits: 2 })}`;
}

export default function ReturnItemSelector({ items, selected, onChange, quote, showDisposition = false }: Props) {
  const getSelected = (saleItemId: string) =>
    selected.find(s => s.saleItemId === saleItemId);

  const handleQtyChange = (item: ReturnableItem, qty: number) => {
    const clamped = Math.min(Math.max(0, qty), item.returnableQuantity);
    const rest    = selected.filter(s => s.saleItemId !== item.saleItemId);
    if (clamped === 0) {
      onChange(rest);
    } else {
      const disposition = getSelected(item.saleItemId)?.disposition ?? 'Resellable';
      onChange([...rest, { saleItemId: item.saleItemId, returnQuantity: clamped, disposition }]);
    }
  };

  // C4 final run (D.4): condition of the returned goods for this line.
  const handleDispositionChange = (item: ReturnableItem, disposition: 'Resellable' | 'Damaged' | 'Quarantined') => {
    onChange(selected.map(s => (s.saleItemId === item.saleItemId ? { ...s, disposition } : s)));
  };

  const totalRefund = selected.reduce((sum, s) => {
    const item = items.find(i => i.saleItemId === s.saleItemId);
    return sum + (item ? lineRefund(item, s.returnQuantity, quote) : 0);
  }, 0);

  const qtyBtnStyle: React.CSSProperties = {
    width: '28px', height: '28px', borderRadius: '6px', border: '1px solid var(--rs-neutral-300)',
    background: 'var(--rs-white)', color: 'var(--rs-neutral-600)', fontSize: '15px',
    lineHeight: 1, cursor: 'pointer',
  };

  return (
    <div style={{ background: 'var(--rs-white)', borderRadius: 'var(--rs-radius)', border: '1px solid var(--rs-neutral-300)', overflow: 'hidden' }}>
      <div style={{ padding: '16px 20px', borderBottom: '1px solid var(--rs-neutral-300)' }}>
        <h2 style={{ margin: 0, fontSize: '15px', fontWeight: 700, color: 'var(--rs-neutral-900)' }}>
          Select Items to Return
        </h2>
        <p style={{ margin: '4px 0 0', fontSize: '12px', color: 'var(--rs-neutral-600)' }}>
          Only items with remaining returnable quantity are shown.
        </p>
      </div>

      {items.length === 0 ? (
        <div style={{ padding: '40px 20px', textAlign: 'center', fontSize: '13px', color: 'var(--rs-neutral-600)' }}>
          All items on this invoice have already been returned.
        </div>
      ) : (
        <>
          <div>
            {items.map((item, index) => {
              const sel = getSelected(item.saleItemId);
              const qty = sel?.returnQuantity ?? 0;
              // W2 slice 4b: a line sold in TIN steps by one TIN and shows tins next to the base quantity.
              const step = unitStep(item.returnableQuantity, item.saleUnitFactor);
              const soldIn = (n: number) => {
                const u = inUnit(n, item.saleUnitCode, item.saleUnitFactor);
                return u ? ` (${u})` : '';
              };

              return (
                <div
                  key={item.saleItemId}
                  style={{
                    padding: '16px 20px', display: 'flex', alignItems: 'center', gap: '16px',
                    borderBottom: index < items.length - 1 ? '1px solid var(--rs-neutral-300)' : 'none',
                  }}
                >
                  {/* Checkbox toggle */}
                  <input
                    type="checkbox"
                    checked={qty > 0}
                    onChange={e => handleQtyChange(item, e.target.checked ? step : 0)}
                    style={{ width: '16px', height: '16px', accentColor: 'var(--rs-primary)', flexShrink: 0 }}
                  />

                  {/* Product info */}
                  <div style={{ flex: 1, minWidth: 0 }}>
                    <p style={{ margin: 0, fontSize: '13px', fontWeight: 600, color: 'var(--rs-neutral-900)', whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis' }}>
                      {item.productName}
                    </p>
                    <p style={{ margin: '2px 0 0', fontSize: '11px', color: 'var(--rs-neutral-600)' }}>
                      SKU: {item.sku}
                      {item.size  && <span style={{ marginLeft: '8px' }}>Size: {item.size}</span>}
                      {item.color && <span style={{ marginLeft: '8px' }}>Color: {item.color}</span>}
                    </p>
                    {showDisposition && qty > 0 && (
                      <label style={{ display: 'inline-flex', alignItems: 'center', gap: '6px', marginTop: '6px', fontSize: '12px', color: 'var(--rs-neutral-600)' }}>
                        Condition
                        <select
                          value={sel?.disposition ?? 'Resellable'}
                          onChange={e => handleDispositionChange(item, e.target.value as 'Resellable' | 'Damaged' | 'Quarantined')}
                          data-testid={`return-disposition-${item.sku}`}
                          style={{ fontSize: '12px', padding: '2px 6px', border: '1px solid var(--rs-neutral-300)', borderRadius: '6px' }}
                        >
                          <option value="Resellable">Resellable — back to stock</option>
                          <option value="Damaged">Damaged — to damaged stock</option>
                          <option value="Quarantined">Quarantined — hold for inspection</option>
                        </select>
                      </label>
                    )}
                  </div>

                  {/* Qty info */}
                  <div style={{ fontSize: '11px', color: 'var(--rs-neutral-600)', textAlign: 'right', flexShrink: 0, width: '112px' }}>
                    <p style={{ margin: 0 }}>Sold: <span style={{ fontWeight: 600, color: 'var(--rs-neutral-900)' }}>{item.soldQuantity}{soldIn(item.soldQuantity)}</span></p>
                    <p style={{ margin: 0 }}>Returned: <span style={{ fontWeight: 600, color: 'var(--rs-neutral-900)' }}>{item.alreadyReturnedQuantity}</span></p>
                    <p style={{ margin: 0 }}>Returnable: <span style={{ fontWeight: 600, color: 'var(--rs-primary)' }}>{item.returnableQuantity}{soldIn(item.returnableQuantity)}</span></p>
                    {qty > 0 && soldIn(qty) && (
                      <p style={{ margin: 0 }} data-testid={`return-in-unit-${item.sku}`}>Returning:{soldIn(qty)}</p>
                    )}
                  </div>

                  {/* Unit price */}
                  <div style={{ fontSize: '13px', color: 'var(--rs-neutral-900)', flexShrink: 0, width: '90px', textAlign: 'right' }}>
                    {formatMoney(item.unitPrice)}
                  </div>

                  {/* Quantity spinner */}
                  <div style={{ display: 'flex', alignItems: 'center', gap: '4px', flexShrink: 0 }}>
                    <button
                      onClick={() => handleQtyChange(item, qty - step)}
                      disabled={qty === 0}
                      style={{ ...qtyBtnStyle, opacity: qty === 0 ? 0.3 : 1, cursor: qty === 0 ? 'not-allowed' : 'pointer' }}
                    >−</button>
                    <input
                      type="number"
                      value={qty}
                      min={0}
                      step={step}
                      max={item.returnableQuantity}
                      onChange={e => handleQtyChange(item, Number(e.target.value))}
                      style={{
                        width: '48px', textAlign: 'center', border: '1px solid var(--rs-neutral-300)',
                        borderRadius: '6px', fontSize: '13px', padding: '4px', outline: 'none',
                      }}
                    />
                    <button
                      onClick={() => handleQtyChange(item, qty + step)}
                      disabled={qty >= item.returnableQuantity}
                      style={{ ...qtyBtnStyle, opacity: qty >= item.returnableQuantity ? 0.3 : 1, cursor: qty >= item.returnableQuantity ? 'not-allowed' : 'pointer' }}
                    >+</button>
                  </div>

                  {/* Line refund */}
                  <div style={{ fontSize: '13px', fontWeight: 700, color: 'var(--rs-neutral-900)', flexShrink: 0, width: '90px', textAlign: 'right' }}>
                    {qty > 0 ? formatMoney(lineRefund(item, qty, quote)) : '—'}
                  </div>
                </div>
              );
            })}
          </div>

          {/* Footer total */}
          <div style={{
            padding: '14px 20px', background: 'var(--rs-neutral-100)', borderTop: '1px solid var(--rs-neutral-300)',
            display: 'flex', justifyContent: 'space-between', alignItems: 'center',
          }}>
            <span style={{ fontSize: '13px', color: 'var(--rs-neutral-600)' }}>
              {selected.length} item type{selected.length !== 1 ? 's' : ''} selected
            </span>
            <div style={{ textAlign: 'right' }}>
              <p style={{ margin: 0, fontSize: '11px', color: 'var(--rs-neutral-600)' }}>Value of goods returned</p>
              <p style={{ margin: 0, fontSize: '18px', fontWeight: 700, color: 'var(--rs-primary)' }}>{formatMoney(totalRefund)}</p>
            </div>
          </div>
        </>
      )}
    </div>
  );
}