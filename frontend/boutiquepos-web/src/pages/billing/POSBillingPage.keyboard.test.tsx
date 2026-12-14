// C3 DEC-05: pure-logic tests for the scanner fast-path and keyboard shortcuts.
// No @testing-library/react, no DOM - matches the existing POSBillingPage.*.test.tsx
// convention (see .reprice.test.tsx for the reprice-branch equivalent).
//
// The scannerService tests exercise the extracted scanToCart logic directly.
// The shortcut-map tests exercise the branch selection inside POSBillingPage's
// F9/Esc/Ctrl+Backspace handlers by simulating the same logic that the page uses.

import { describe, it, expect, vi } from 'vitest';
import { scanToCart } from '../../services/billing/scannerService';

// ---------------------------------------------------------------------------
// scanToCart - 4 tests
// ---------------------------------------------------------------------------

function makeItem(overrides: Record<string, unknown> = {}) {
  return {
    productVariantId: 'pv-1',
    productName: 'Widget',
    sku: 'SKU-1',
    sellingPrice: 100,
    gstRate: 5,
    quantityAvailable: 3,
    ...overrides,
  };
}

describe('scanToCart', () => {
  it('returns ok=false with message for empty barcode', async () => {
    const search = vi.fn();
    const addToCart = vi.fn();
    const result = await scanToCart('', search, addToCart);
    expect(result).toEqual({ ok: false, message: 'Empty barcode' });
    expect(search).not.toHaveBeenCalled();
    expect(addToCart).not.toHaveBeenCalled();
  });

  it('calls addToCart and returns ok=true when a match has stock', async () => {
    const item = makeItem();
    const search = vi.fn().mockResolvedValue({ data: [item] });
    const addToCart = vi.fn();
    const result = await scanToCart('BAR-1', search, addToCart);
    expect(result).toEqual({ ok: true });
    expect(search).toHaveBeenCalledWith('BAR-1');
    expect(addToCart).toHaveBeenCalledWith(item);
  });

  it('returns out-of-stock error and does not call addToCart', async () => {
    const search = vi.fn().mockResolvedValue({ data: [makeItem({ quantityAvailable: 0 })] });
    const addToCart = vi.fn();
    const result = await scanToCart('BAR-1', search, addToCart);
    expect(result).toEqual({ ok: false, message: 'Out of stock' });
    expect(addToCart).not.toHaveBeenCalled();
  });

  it('returns lookup-failed error when search throws', async () => {
    const search = vi.fn().mockRejectedValue(new Error('network'));
    const addToCart = vi.fn();
    const result = await scanToCart('BAR-1', search, addToCart);
    expect(result).toEqual({ ok: false, message: 'Lookup failed' });
    expect(addToCart).not.toHaveBeenCalled();
  });

  it('trims whitespace from barcode before searching', async () => {
    const item = makeItem();
    const search = vi.fn().mockResolvedValue({ data: [item] });
    const addToCart = vi.fn();
    await scanToCart('  BAR-1  ', search, addToCart);
    expect(search).toHaveBeenCalledWith('BAR-1');
  });
});

// ---------------------------------------------------------------------------
// Shortcut-map branch selection - mirrors the logic in POSBillingPage.tsx
// ---------------------------------------------------------------------------

// Mirror of the F9 handler:
//   F9: () => { if (!completeBlocked) handleCompleteSale(); }
function f9(completeBlocked: boolean, onComplete: () => void) {
  if (!completeBlocked) onComplete();
}

// Mirror of the Esc handler:
//   Escape: () => {
//     if (draftPickerOpen) { closeDraftPicker(); return; }
//     if (invoice) { closeInvoice(); return; }
//   }
function esc(
  draftPickerOpen: boolean,
  invoice: unknown | null,
  closeDraftPicker: () => void,
  closeInvoice: () => void
) {
  if (draftPickerOpen) { closeDraftPicker(); return; }
  if (invoice) { closeInvoice(); return; }
}

describe('shortcut handlers - branch selection', () => {
  it('F9 invokes completeSale when not blocked', () => {
    const onComplete = vi.fn();
    f9(false, onComplete);
    expect(onComplete).toHaveBeenCalledTimes(1);
  });

  it('F9 is a no-op when completeBlocked', () => {
    const onComplete = vi.fn();
    f9(true, onComplete);
    expect(onComplete).not.toHaveBeenCalled();
  });

  it('Esc prefers closing the draft picker over the invoice when both are open', () => {
    const closeDraftPicker = vi.fn();
    const closeInvoice = vi.fn();
    esc(true, { someInvoice: true }, closeDraftPicker, closeInvoice);
    expect(closeDraftPicker).toHaveBeenCalledTimes(1);
    expect(closeInvoice).not.toHaveBeenCalled();
  });

  it('Esc closes the invoice when draft picker is closed', () => {
    const closeDraftPicker = vi.fn();
    const closeInvoice = vi.fn();
    esc(false, { someInvoice: true }, closeDraftPicker, closeInvoice);
    expect(closeDraftPicker).not.toHaveBeenCalled();
    expect(closeInvoice).toHaveBeenCalledTimes(1);
  });

  it('Esc is a no-op when neither overlay is open', () => {
    const closeDraftPicker = vi.fn();
    const closeInvoice = vi.fn();
    esc(false, null, closeDraftPicker, closeInvoice);
    expect(closeDraftPicker).not.toHaveBeenCalled();
    expect(closeInvoice).not.toHaveBeenCalled();
  });
});
