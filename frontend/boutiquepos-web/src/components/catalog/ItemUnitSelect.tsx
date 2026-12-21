// W1 slice 6c (NR-05): choose the unit a quantity is typed in, on Stock Entry and PO lines.
// Shows nothing for items with no units (they work as before). "" = the base unit.
// The server converts the quantity exactly to the base unit and refuses what does not convert.
import { useEffect, useState } from 'react';
import { variantUnitService } from '../../services/catalog/variantUnitService';
import type { VariantUnit } from '../../types/units';

interface Props {
  productId?: string;
  variantId: string;
  value: string; // unit id, or "" for the base unit
  quantity: number; // the typed quantity, for the "= 24 PCS" line
  onChange: (unit: VariantUnit | null, quantity?: number) => void; // null = base unit
  // Editing a saved line: choose this unit again (if the item still has it) with the typed quantity.
  restore?: { code: string; quantity: number };
  // W2 slice 4a: the line under the select ("Cost price is per ..." on purchase screens).
  // Billing passes "price" so the note speaks about the selling price instead.
  noteAbout?: 'cost' | 'price';
}

export default function ItemUnitSelect({ productId, variantId, value, quantity, onChange, restore, noteAbout = 'cost' }: Props) {
  const [units, setUnits] = useState<VariantUnit[]>([]);

  useEffect(() => {
    let stale = false;
    setUnits([]);
    if (!productId || !variantId) return;
    variantUnitService.getAll(productId, variantId)
      .then(({ data }) => {
        if (stale) return;
        setUnits(data);
        const again = restore && data.find((u) => !u.isBase && u.code === restore.code);
        if (again) onChange(again, restore.quantity);
      })
      .catch(() => {
        if (!stale) setUnits([]); // no units shown: the quantity is in the base unit, as before
      });
    return () => {
      stale = true;
    };
    // Load once per item; onChange and restore are only used for this first load.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [productId, variantId]);

  const base = units.find((u) => u.isBase);
  if (!base) return null;

  const chosen = units.find((u) => !u.isBase && u.unitId === value);
  const baseQuantity = chosen ? quantity * chosen.factor : null;

  return (
    <div>
      <select
        aria-label="Unit"
        value={chosen ? chosen.unitId : ''}
        onChange={(e) => onChange(units.find((u) => !u.isBase && u.unitId === e.target.value) ?? null)}
        style={{ width: '100%', fontSize: '13px', padding: '6px 8px', boxSizing: 'border-box' }}
      >
        <option value="">{base.code} (base unit)</option>
        {units.filter((u) => !u.isBase).map((u) => (
          <option key={u.unitId} value={u.unitId}>{u.code} (1 = {u.factor} {base.code})</option>
        ))}
      </select>
      {chosen && (
        <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', margin: '4px 0 0 0' }}>
          = {Number.isFinite(baseQuantity) ? Number(baseQuantity!.toFixed(6)) : '?'} {base.code}. {noteAbout === 'price' ? 'Price' : 'Cost price'} is per {base.code}.
        </p>
      )}
    </div>
  );
}
