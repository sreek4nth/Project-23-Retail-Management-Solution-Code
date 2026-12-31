import type { CartItem, DiscountType } from '../../types/billing';
import { calculateLineDiscountAmount } from '../../services/billing/saleCalculator';
import { requiresManagerApproval } from '../../services/billing/discountThreshold';
import { effectiveUnitPrice, listUnitPrice, parseOverridePrice } from '../../services/billing/priceOverride';
import { useState } from 'react';
import ItemUnitSelect from '../catalog/ItemUnitSelect';
import type { VariantUnit } from '../../types/units';

interface BillingCartPanelProps {
  items: CartItem[];
  onUpdateQuantity: (productVariantId: string, quantity: number) => void;
  onRemove: (productVariantId: string) => void;
  onUpdateLineDiscount: (productVariantId: string, type?: DiscountType, value?: number) => void;
  // C4 P0-5: set (number) or clear (undefined) a manual selling price.
  onUpdatePrice?: (productVariantId: string, price: number | undefined) => void;
  // W1 slice 7c: choose a selling rate (undefined = selling price). Shown only when given,
  // and only for items that have rates. rateNames[0] is the name of rate 1.
  onUpdateRate?: (productVariantId: string, slot: number | undefined) => void;
  rateNames?: string[];
  // W2 slice 4a (GAP-W1-026): sell the line in one of the item's units (null = base unit).
  // Shown only when given, and only for items that have units.
  onUpdateUnit?: (productVariantId: string, unit: VariantUnit | null, enteredQuantity?: number) => void;
  // P2b (productization): 'table' = one compact row per line (the counter); 'cards' = the page layout as before.
  layout?: 'cards' | 'table';
}

export default function BillingCartPanel({
  items,
  onUpdateQuantity,
  onRemove,
  onUpdateLineDiscount,
  onUpdatePrice,
  onUpdateRate,
  rateNames = ['Rate 1', 'Rate 2', 'Rate 3', 'Rate 4', 'Rate 5'],
  onUpdateUnit,
  layout = 'cards',
}: BillingCartPanelProps) {
  const subtotal = items.reduce((sum, item) => sum + effectiveUnitPrice(item) * item.quantity, 0);
  // C4 P0-5: per-line draft text for the price box, so partial typing ("12.")
  // is not rejected mid-keystroke; committed on blur/Enter.
  const [priceDrafts, setPriceDrafts] = useState<Record<string, string>>({});
  const [priceErrors, setPriceErrors] = useState<Record<string, string>>({});

  const commitPrice = (item: CartItem) => {
    if (!onUpdatePrice) return;
    const raw = priceDrafts[item.productVariantId];
    if (raw === undefined) return;
    const parsed = parseOverridePrice(raw);
    if (parsed === null) {
      setPriceErrors((e) => ({ ...e, [item.productVariantId]: 'Enter a price above 0 with up to 2 decimals.' }));
      return;
    }
    setPriceErrors((e) => { const n = { ...e }; delete n[item.productVariantId]; return n; });
    setPriceDrafts((d) => { const n = { ...d }; delete n[item.productVariantId]; return n; });
    onUpdatePrice(item.productVariantId, parsed === listUnitPrice(item) ? undefined : parsed);
  };

  const handleQuantityChange = (item: CartItem, rawValue: string) => {
    const parsed = parseInt(rawValue, 10);
    if (isNaN(parsed)) return;
    // W2 slice 4a: a line in another unit is typed in that unit (whole units); the base
    // quantity follows. At most what is in stock, at least 1 unit.
    if (item.unitId && item.unitFactor && onUpdateUnit) {
      const maxUnits = Math.max(1, Math.floor(item.quantityAvailable / item.unitFactor));
      const entered = Math.max(1, Math.min(parsed, maxUnits));
      onUpdateUnit(item.productVariantId, { unitId: item.unitId, code: item.unitCode ?? '', factor: item.unitFactor } as VariantUnit, entered);
      return;
    }
    const clamped = Math.max(1, Math.min(parsed, item.quantityAvailable));
    onUpdateQuantity(item.productVariantId, clamped);
  };

  // P2b (productization): the counter's bill lines as one compact table row each (idea of the design package's
  // counter grid, rebuilt here). The same fields, rules and handlers as the card layout below; notes that need more
  // room (price change approval, discount over the limit, a wrong price) go in a thin row under the line.
  if (layout === 'table') {
    const clearPrice = (item: CartItem) => {
      setPriceDrafts((d) => { const n = { ...d }; delete n[item.productVariantId]; return n; });
      onUpdatePrice?.(item.productVariantId, undefined);
    };
    return (
      <div className="rms-cart-table">
        <table className="rms-counter-grid" aria-label="Bill lines">
          <thead>
            <tr>
              <th>#</th><th>Item</th><th className="right">Stock</th><th className="right">Qty</th><th>Unit</th><th className="right">Price ₹</th>
              <th>Discount</th><th className="right">GST</th><th className="right">Amount ₹</th><th><span className="rms-visually-hidden">Remove</span></th>
            </tr>
          </thead>
          <tbody>
            {items.length === 0 && (
              <tr><td colSpan={10} className="empty">No items added yet. Scan a barcode or press F2 to find an item.</td></tr>
            )}
            {items.map((item, index) => {
              const lineSubtotal = effectiveUnitPrice(item) * item.quantity;
              const overridden = item.overrideUnitPrice !== undefined;
              const lineDiscount = calculateLineDiscountAmount(lineSubtotal, item.lineDiscountType, item.lineDiscountValue);
              const lineOverLimit = requiresManagerApproval(item.lineDiscountType, item.lineDiscountValue, lineSubtotal);
              const fixed = !!item.estimateLineId;
              const hasRates = !!(onUpdateRate && item.rates && item.rates.length > 0 && !fixed);
              const notes = overridden || lineOverLimit || !!priceErrors[item.productVariantId] || fixed || hasRates;
              return [
                <tr key={item.productVariantId} data-testid={`cart-line-${item.productVariantId}`}>
                  <td>{index + 1}</td>
                  <td className="item">
                    <strong>{item.productName}</strong> <span className="rms-muted">{item.sku}{item.size ? ` · ${item.size}${item.color ? `, ${item.color}` : ''}` : ''}</span>
                    {item.unitId && item.unitFactor && (
                      <div className="rms-muted" data-testid={`unit-price-${item.productVariantId}`}>
                        ₹{(effectiveUnitPrice(item) * item.unitFactor).toFixed(2)} per {item.unitCode} ({item.quantity} in base unit)
                      </div>
                    )}
                  </td>
                  <td className="right" data-testid={`stock-${item.productVariantId}`}>{item.unitId && item.unitFactor ? Math.floor(item.quantityAvailable / item.unitFactor) : item.quantityAvailable}</td>
                  <td className="right">
                    <input type="number" aria-label="Quantity" className="rms-cart-qty" min={1}
                      max={item.unitId && item.unitFactor ? Math.max(1, Math.floor(item.quantityAvailable / item.unitFactor)) : item.quantityAvailable}
                      value={item.unitId ? item.enteredQuantity ?? 1 : item.quantity} disabled={fixed}
                      onChange={(e) => handleQuantityChange(item, e.target.value)} />
                  </td>
                  <td className="unit">
                    {onUpdateUnit && item.productId && !fixed
                      ? <ItemUnitSelect productId={item.productId} variantId={item.productVariantId} value={item.unitId ?? ''}
                          quantity={item.enteredQuantity ?? item.quantity} noteAbout="price"
                          onChange={(unit) => onUpdateUnit(item.productVariantId, unit, unit ? 1 : undefined)} />
                      : <span>{item.unitCode ?? ''}</span>}
                  </td>
                  <td className="right">
                    {onUpdatePrice && !fixed ? (
                      <input id={`price-${item.productVariantId}`} aria-label={`Sell at for ${item.sku}`} className="rms-cart-price" inputMode="decimal"
                        placeholder={listUnitPrice(item).toFixed(2)}
                        value={priceDrafts[item.productVariantId] ?? (overridden ? String(item.overrideUnitPrice) : '')}
                        onChange={(e) => setPriceDrafts((d) => ({ ...d, [item.productVariantId]: e.target.value }))}
                        onBlur={() => commitPrice(item)} onKeyDown={(e) => { if (e.key === 'Enter') commitPrice(item); }} />
                    ) : <>{effectiveUnitPrice(item).toFixed(2)}</>}
                  </td>
                  <td>
                    <select aria-label={`Discount for ${item.sku}`} value={item.lineDiscountType ?? ''}
                      onChange={(e) => onUpdateLineDiscount(item.productVariantId, (e.target.value || undefined) as DiscountType | undefined, item.lineDiscountValue)}>
                      <option value="">None</option><option value="Percentage">%</option><option value="Fixed">₹</option>
                    </select>
                    {item.lineDiscountType && (
                      <input type="number" min={0} aria-label={`Discount value for ${item.sku}`} className="rms-cart-disc" value={item.lineDiscountValue ?? ''}
                        onChange={(e) => onUpdateLineDiscount(item.productVariantId, item.lineDiscountType, Number(e.target.value) || undefined)} />
                    )}
                  </td>
                  <td className="right">{item.gstRate}%</td>
                  <td className="right">
                    <strong>{(lineSubtotal - lineDiscount).toFixed(2)}</strong>
                    {lineDiscount > 0 && <div className="rms-muted">−{lineDiscount.toFixed(2)}</div>}
                  </td>
                  <td><button type="button" className="rms-button" aria-label="Remove" title={`Remove ${item.sku}`} onClick={() => onRemove(item.productVariantId)}>×</button></td>
                </tr>,
                notes && (
                  <tr key={`${item.productVariantId}-notes`} className="rms-cart-notes">
                    <td />
                    <td colSpan={9}>
                      {hasRates && (
                        <label className="rms-cart-rate">Rate{' '}
                          <select id={`rate-${item.productVariantId}`} aria-label={`Rate for ${item.sku}`} value={item.rateSlot ?? ''}
                            onChange={(e) => onUpdateRate!(item.productVariantId, e.target.value === '' ? undefined : Number(e.target.value))}>
                            <option value="">Selling price ₹{item.sellingPrice.toFixed(2)}</option>
                            {item.rates!.map((r) => <option key={r.slot} value={r.slot}>{rateNames[r.slot - 1]} ₹{r.price.toFixed(2)}</option>)}
                          </select>{' '}
                        </label>
                      )}
                      {fixed && <span data-testid={`estimate-note-${item.productVariantId}`}>From estimate {item.estimateNumber}: quantity, unit and price are fixed. </span>}
                      {overridden && <span className="warn">Price change needs manager approval (list ₹{listUnitPrice(item).toFixed(2)}). <button type="button" className="ui-button is-text" onClick={() => clearPrice(item)}>{item.rateName ? `Use ${item.rateName}` : 'Use catalogue price'}</button> </span>}
                      {lineOverLimit && <span className="warn">&gt;10% requires manager approval. </span>}
                      {priceErrors[item.productVariantId] && <span role="alert" className="warn">{priceErrors[item.productVariantId]}</span>}
                    </td>
                  </tr>
                ),
              ];
            })}
          </tbody>
        </table>
        {/* P5d: the counter shows "Before discount" in the bill summary, so the table has no subtotal line. */}
      </div>
    );
  }

  return (
    <div style={{ display: 'flex', flexDirection: 'column', height: '100%' }}>
      <h3 style={{ fontSize: '16px', fontWeight: 600, margin: '0 0 12px 0', color: 'var(--rs-neutral-900)' }}>
        Cart
      </h3>

      <div style={{ flex: 1, overflowY: 'auto' }}>
        {items.length === 0 && (
          <p style={{ color: 'var(--rs-neutral-600)', fontSize: '13px' }}>No items added yet.</p>
        )}

        {items.map((item) => {
          const lineSubtotal = effectiveUnitPrice(item) * item.quantity;
          const overridden = item.overrideUnitPrice !== undefined;
          const lineDiscount = calculateLineDiscountAmount(
            lineSubtotal,
            item.lineDiscountType,
            item.lineDiscountValue
          );
          const lineOverLimit = requiresManagerApproval(item.lineDiscountType, item.lineDiscountValue, lineSubtotal);

          return (
            <div key={item.productVariantId} style={{ padding: '10px 0', borderBottom: '1px solid var(--rs-neutral-300)' }}>
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                <div style={{ flex: 1 }}>
                  <div style={{ fontSize: '14px', fontWeight: 500, color: 'var(--rs-neutral-900)' }}>
                    {item.productName} — {item.sku}
                    {item.size ? ` (${item.size}${item.color ? `, ${item.color}` : ''})` : ''}
                  </div>
                  <div style={{ fontSize: '12px', color: 'var(--rs-neutral-600)' }}>
                    {overridden ? (
                      <>
                        <span style={{ textDecoration: 'line-through', marginRight: '6px' }}>₹{listUnitPrice(item).toFixed(2)}</span>
                        <span style={{ color: 'var(--rs-neutral-900)', fontWeight: 600 }}>₹{effectiveUnitPrice(item).toFixed(2)} each</span>
                      </>
                    ) : (
                      <>₹{listUnitPrice(item).toFixed(2)} each{item.rateName ? ` (${item.rateName})` : ''}</>
                    )}
                    {item.estimateLineId && (
                      <span data-testid={`estimate-note-${item.productVariantId}`}>
                        {' '}· from estimate {item.estimateNumber}: quantity, unit and price are fixed
                      </span>
                    )}
                    {item.unitId && item.unitFactor && (
                      <span data-testid={`unit-price-${item.productVariantId}`}>
                        {' '}· ₹{(effectiveUnitPrice(item) * item.unitFactor).toFixed(2)} per {item.unitCode} ({item.quantity} in base unit)
                      </span>
                    )}
                  </div>
                </div>

                <input
                  type="number"
                  aria-label="Quantity"
                  min={1}
                  max={item.unitId && item.unitFactor ? Math.max(1, Math.floor(item.quantityAvailable / item.unitFactor)) : item.quantityAvailable}
                  value={item.unitId ? item.enteredQuantity ?? 1 : item.quantity}
                  disabled={!!item.estimateLineId}
                  onChange={(e) => handleQuantityChange(item, e.target.value)}
                  style={{
                    width: '56px',
                    padding: '4px 6px',
                    borderRadius: 'var(--rs-radius)',
                    border: '1px solid var(--rs-neutral-300)',
                    textAlign: 'center',
                    marginRight: '12px',
                  }}
                />

                <div style={{ width: '80px', textAlign: 'right', fontSize: '14px', fontWeight: 500, color: 'var(--rs-neutral-900)' }}>
                  ₹{lineSubtotal.toFixed(2)}
                </div>

                <button
                  onClick={() => onRemove(item.productVariantId)}
                  style={{
                    marginLeft: '12px',
                    background: 'none',
                    border: 'none',
                    color: 'var(--rs-danger)',
                    cursor: 'pointer',
                    fontSize: '13px',
                  }}
                >
                  Remove
                </button>
              </div>

              {/* Line-level discount controls (Module 3.3) */}
              <div style={{ display: 'flex', alignItems: 'center', gap: '8px', marginTop: '6px' }}>
                <span style={{ fontSize: '12px', color: 'var(--rs-neutral-600)' }}>Discount:</span>
                <select
                  value={item.lineDiscountType ?? ''}
                  onChange={(e) =>
                    onUpdateLineDiscount(
                      item.productVariantId,
                      (e.target.value || undefined) as DiscountType | undefined,
                      item.lineDiscountValue
                    )
                  }
                  style={{ fontSize: '12px', padding: '2px 4px', borderRadius: '4px', border: '1px solid var(--rs-neutral-300)' }}
                >
                  <option value="">None</option>
                  <option value="Percentage">%</option>
                  <option value="Fixed">₹ Fixed</option>
                </select>
                <input
                  type="number"
                  min={0}
                  disabled={!item.lineDiscountType}
                  value={item.lineDiscountValue ?? ''}
                  onChange={(e) =>
                    onUpdateLineDiscount(item.productVariantId, item.lineDiscountType, Number(e.target.value) || undefined)
                  }
                  style={{ width: '64px', fontSize: '12px', padding: '2px 4px', borderRadius: '4px', border: '1px solid var(--rs-neutral-300)' }}
                />
                {lineDiscount > 0 && (
                  <span style={{ fontSize: '12px', color: 'var(--rs-success)' }}>
                    −₹{lineDiscount.toFixed(2)} → ₹{(lineSubtotal - lineDiscount).toFixed(2)}
                  </span>
                )}
                {lineOverLimit && (
                  <span style={{ fontSize: '12px', color: 'var(--rs-danger)', marginLeft: '8px' }}>
                    &gt;10% requires manager approval
                  </span>
                )}
              </div>

              {/* W2 slice 4a: unit for this line (only items that have units show a choice) */}
              {onUpdateUnit && item.productId && !item.estimateLineId && (
                <div style={{ marginTop: '6px', maxWidth: '260px' }}>
                  <ItemUnitSelect
                    productId={item.productId}
                    variantId={item.productVariantId}
                    value={item.unitId ?? ''}
                    quantity={item.enteredQuantity ?? item.quantity}
                    noteAbout="price"
                    onChange={(unit) => onUpdateUnit(item.productVariantId, unit, unit ? 1 : undefined)}
                  />
                </div>
              )}

              {/* W1 slice 7c: selling rate for this line */}
              {onUpdateRate && item.rates && item.rates.length > 0 && !item.estimateLineId && (
                <div style={{ display: 'flex', alignItems: 'center', gap: '8px', marginTop: '6px' }}>
                  <label htmlFor={`rate-${item.productVariantId}`} style={{ fontSize: '12px', color: 'var(--rs-neutral-600)' }}>
                    Rate
                  </label>
                  <select
                    id={`rate-${item.productVariantId}`}
                    value={item.rateSlot ?? ''}
                    onChange={(e) => onUpdateRate(item.productVariantId, e.target.value === '' ? undefined : Number(e.target.value))}
                    style={{ fontSize: '12px', padding: '2px 4px', borderRadius: '4px', border: '1px solid var(--rs-neutral-300)' }}
                  >
                    <option value="">Selling price ₹{item.sellingPrice.toFixed(2)}</option>
                    {item.rates.map((r) => (
                      <option key={r.slot} value={r.slot}>{rateNames[r.slot - 1]} ₹{r.price.toFixed(2)}</option>
                    ))}
                  </select>
                </div>
              )}

              {/* C4 P0-5: manual selling price (manager approval required) */}
              {onUpdatePrice && !item.estimateLineId && (
                <div style={{ display: 'flex', alignItems: 'center', gap: '8px', marginTop: '6px' }}>
                  <label htmlFor={`price-${item.productVariantId}`} style={{ fontSize: '12px', color: 'var(--rs-neutral-600)' }}>
                    Sell at ₹
                  </label>
                  <input
                    id={`price-${item.productVariantId}`}
                    inputMode="decimal"
                    placeholder={listUnitPrice(item).toFixed(2)}
                    value={priceDrafts[item.productVariantId] ?? (overridden ? String(item.overrideUnitPrice) : '')}
                    onChange={(e) => setPriceDrafts((d) => ({ ...d, [item.productVariantId]: e.target.value }))}
                    onBlur={() => commitPrice(item)}
                    onKeyDown={(e) => { if (e.key === 'Enter') commitPrice(item); }}
                    style={{ width: '80px', fontSize: '12px', padding: '2px 4px', borderRadius: '4px', border: '1px solid var(--rs-neutral-300)' }}
                  />
                  {overridden && (
                    <>
                      <span style={{ fontSize: '12px', color: 'var(--rs-danger)' }}>Price change needs manager approval</span>
                      <button
                        onClick={() => { setPriceDrafts((d) => { const n = { ...d }; delete n[item.productVariantId]; return n; }); onUpdatePrice(item.productVariantId, undefined); }}
                        style={{ fontSize: '12px', background: 'none', border: 'none', color: 'var(--rs-primary)', cursor: 'pointer' }}
                      >
                        {item.rateName ? `Use ${item.rateName}` : 'Use catalogue price'}
                      </button>
                    </>
                  )}
                  {priceErrors[item.productVariantId] && (
                    <span role="alert" style={{ fontSize: '12px', color: 'var(--rs-danger)' }}>{priceErrors[item.productVariantId]}</span>
                  )}
                </div>
              )}
            </div>
          );
        })}
      </div>

      <div
        style={{
          borderTop: '1px solid var(--rs-neutral-300)',
          paddingTop: '12px',
          marginTop: '12px',
          display: 'flex',
          justifyContent: 'space-between',
          fontSize: '15px',
          fontWeight: 600,
          color: 'var(--rs-neutral-900)',
        }}
      >
        <span>Subtotal (before discounts)</span>
        <span>₹{subtotal.toFixed(2)}</span>
      </div>
    </div>
  );
}
