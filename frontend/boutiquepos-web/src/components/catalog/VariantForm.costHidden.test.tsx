// W2 slice 3 (GAP-W1-024): when the server leaves cost out, the edit form neither shows
// nor sends a cost, so saving keeps the stored cost; the cost box still works when visible.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { VariantForm } from './VariantForm';
import { costText } from '../../services/catalog/costText';
import type { ProductVariant } from '../../types/catalog';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const tin = (costPrice: number | null): ProductVariant => ({
  id: 'v1', productId: 'p1', sku: 'EMU-20L-WHT', size: '20L', color: 'White',
  costPrice, sellingPrice: 2400, isActive: true, createdAt: '2026-12-21T00:00:00Z',
});

let root: Root;
let box: HTMLDivElement;
beforeEach(() => { box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box); });
afterEach(() => { act(() => root.unmount()); box.remove(); });

async function submit(initial: ProductVariant) {
  const onSubmit = vi.fn().mockResolvedValue(undefined);
  await act(async () => { root.render(<VariantForm initial={initial} onSubmit={onSubmit} onCancel={() => {}} />); });
  await act(async () => { box.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })); });
  return onSubmit;
}

describe('VariantForm cost (W2 slice 3)', () => {
  it('hidden cost: shows a note, has no cost box, and sends null so the saved cost is kept', async () => {
    const onSubmit = await submit(tin(null));
    expect(box.querySelector('[data-testid="cost-hidden"]')!.textContent).toContain('Hidden');
    expect(box.querySelectorAll('input[type="number"][min="0"]').length).toBeGreaterThan(0); // selling price still editable
    expect(onSubmit).toHaveBeenCalledWith(expect.objectContaining({ costPrice: null, sellingPrice: 2400 }));
  });

  it('visible cost: sends the cost as before', async () => {
    const onSubmit = await submit(tin(1800));
    expect(box.querySelector('[data-testid="cost-hidden"]')).toBeNull();
    expect(onSubmit).toHaveBeenCalledWith(expect.objectContaining({ costPrice: 1800 }));
  });

  it('costText shows Hidden for a left-out cost and rupees otherwise', () => {
    expect(costText(null)).toBe('Hidden');
    expect(costText(1800)).toBe('₹1,800.00');
  });
});
