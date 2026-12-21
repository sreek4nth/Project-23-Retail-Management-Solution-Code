import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import ReturnItemSelector from './ReturnItemSelector';
import { inUnit, unitStep } from '../../services/units/unitCount';
import type { ReturnableItem } from '../../types/returns';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

// W2 slice 4b (GAP-W1-026): a line sold as 2 TIN (TIN = 20 LTR) is returned tin by tin.
const tinLine: ReturnableItem = {
  saleItemId: 's1', productVariantId: 'v1', productName: 'Interior emulsion', sku: 'EMU-WHT',
  soldQuantity: 40, alreadyReturnedQuantity: 0, returnableQuantity: 40, unitPrice: 120, maxRefundableAmount: 4800,
  saleUnitCode: 'TIN', saleUnitFactor: 20,
};

let root: Root;
let box: HTMLDivElement;
beforeEach(() => { box = document.createElement('div'); root = createRoot(box); });
afterEach(() => act(() => root.unmount()));

describe('ReturnItemSelector units (W2 slice 4b)', () => {
  it('shows the sold unit and adds one tin (20 LTR) per click', async () => {
    const onChange = vi.fn();
    await act(async () => root.render(<ReturnItemSelector items={[tinLine]} selected={[]} onChange={onChange} />));
    expect(box.textContent).toContain('Sold: 40 (2 TIN)');
    const plus = Array.from(box.querySelectorAll('button')).find((b) => b.textContent === '+')!;
    await act(async () => plus.click());
    expect(onChange).toHaveBeenLastCalledWith([expect.objectContaining({ saleItemId: 's1', returnQuantity: 20 })]);
  });

  it('counts in units only for whole units', () => {
    expect(inUnit(40, 'TIN', 20)).toBe('2 TIN');
    expect(inUnit(25, 'TIN', 20)).toBeNull();
    expect(inUnit(5, null, null)).toBeNull();
    expect(unitStep(40, 20)).toBe(20);
    expect(unitStep(25, 20)).toBe(1);   // 5 LTR already returned: step in litres
    expect(unitStep(3, null)).toBe(1);
  });
});
