// A03 regression tests for the Process Exchange replacement-item search.
//
// Root cause (see A03 investigation + fix): ExchangeProductPicker.tsx used to
// call a non-existent endpoint ('/products/variants/search'). The backend's
// SPA fallback answered that unmatched route with HTTP 200 + index.html
// instead of a 404, so the HTML string landed in `results` and
// `results.map()` threw during render. With no React ErrorBoundary anywhere
// in the app, that blanked the entire page.
//
// This file has two parts, matching the project's existing no-RTL
// convention (see POSBillingPage.*.test.tsx) plus a small amount of raw
// react-dom rendering (no @testing-library/react — not a project
// dependency) where the requirement can only be proven by actually
// rendering the component:
//
//   1. Pure-logic tests for the two exported guards
//      (parseVariantSearchResponse, isSelectableVariant) — fast, no DOM.
//   2. Minimal real-render tests (react-dom/client + act) proving the
//      component itself never crashes on a malformed response, renders
//      valid/empty results safely, and that selection still works.

import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';

// Silence React's benign dev warning: this project does not use
// @testing-library/react, which normally sets this flag itself.
(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import ExchangeProductPicker, {
  parseVariantSearchResponse,
  isSelectableVariant,
} from './ExchangeProductPicker';
import type { SellableProductSearchResult } from '../../types/billing';

// ---------------------------------------------------------------------------
// productSearchService mock — the real, working endpoint this component now
// reuses (GET /product-search via productSearchService.search()).
// ---------------------------------------------------------------------------
vi.mock('../../services/billing/productSearchService', () => ({
  productSearchService: { search: vi.fn() },
}));
import { productSearchService } from '../../services/billing/productSearchService';

function makeVariant(overrides: Partial<SellableProductSearchResult> = {}): SellableProductSearchResult {
  return {
    productVariantId: 'pv-1',
    productId: 'p-1',
    productName: 'Walkthrough Kurthi',
    productCode: 'WALK-KURTHI',
    sku: 'WALK-KURTHI-M',
    size: 'M',
    color: 'Blue',
    categoryName: 'Kurthis',
    sellingPrice: 1680,
    gstRate: 5,
    quantityAvailable: 3,
    isTaxInclusive: true,
    ...overrides,
  };
}

function noop() {}

const baseProps = {
  selectedVariantId: '',
  selectedVariantSku: '',
  selectedVariantName: '',
  selectedVariantPrice: 0,
  // A03 GST-reconciliation fix: now required so the selected-variant preview
  // total can be priced GST-inclusive via calculateSale().
  selectedVariantGstRate: 0,
  selectedVariantIsTaxInclusive: false,
  onVariantSelected: noop,
  replacementQuantity: 1,
  onQuantityChange: noop,
};

// ---------------------------------------------------------------------------
// 1. Pure-logic tests — no DOM.
// ---------------------------------------------------------------------------

describe('parseVariantSearchResponse (A03 — defensive response validation)', () => {
  it('returns the array unchanged when the response is a valid array', () => {
    const variants = [makeVariant()];
    expect(parseVariantSearchResponse(variants)).toBe(variants);
  });

  it('returns [] for an HTML string (the SPA-fallback failure mode that blanked the page)', () => {
    const htmlFallback = '<!doctype html><html><head></head><body><div id="root"></div></body></html>';
    expect(parseVariantSearchResponse(htmlFallback)).toEqual([]);
  });

  it('returns [] for a non-array object (e.g. a paginated { items: [...] } envelope)', () => {
    expect(parseVariantSearchResponse({ items: [makeVariant()] })).toEqual([]);
  });

  it('returns [] for null/undefined', () => {
    expect(parseVariantSearchResponse(null)).toEqual([]);
    expect(parseVariantSearchResponse(undefined)).toEqual([]);
  });

  it('returns [] for an empty array unchanged (identity, not re-wrapped)', () => {
    const empty: SellableProductSearchResult[] = [];
    expect(parseVariantSearchResponse(empty)).toBe(empty);
  });
});

describe('isSelectableVariant (A03 — only sellable, in-stock variants are selectable)', () => {
  it('is true when quantityAvailable > 0', () => {
    expect(isSelectableVariant(makeVariant({ quantityAvailable: 1 }))).toBe(true);
  });

  it('is false when quantityAvailable is 0', () => {
    expect(isSelectableVariant(makeVariant({ quantityAvailable: 0 }))).toBe(false);
  });

  it('is false when quantityAvailable is negative', () => {
    expect(isSelectableVariant(makeVariant({ quantityAvailable: -1 }))).toBe(false);
  });
});

// ---------------------------------------------------------------------------
// 2. Minimal real-render tests — proves the component itself never crashes.
// ---------------------------------------------------------------------------

function setInputValue(input: HTMLInputElement, value: string) {
  act(() => {
    const setter = Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, 'value')!.set!;
    setter.call(input, value);
    input.dispatchEvent(new Event('input', { bubbles: true }));
  });
}

async function flush() {
  await act(async () => {
    await Promise.resolve();
    await Promise.resolve();
  });
}

describe('ExchangeProductPicker — replacement search (A03 regression)', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(() => {
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    vi.clearAllMocks();
  });

  afterEach(() => {
    act(() => { root.unmount(); });
    container.remove();
  });

  function searchInput(): HTMLInputElement {
    return container.querySelector('input[placeholder="Search by product name or SKU…"]') as HTMLInputElement;
  }

  it('uses the existing working search endpoint (productSearchService.search), not a one-off API call', async () => {
    (productSearchService.search as any).mockResolvedValue({ data: [makeVariant()] });

    act(() => { root.render(<ExchangeProductPicker {...baseProps} />); });
    setInputValue(searchInput(), 'kurthi');
    await flush();

    expect(productSearchService.search).toHaveBeenCalledWith('kurthi');
  });

  it('renders valid search results correctly', async () => {
    (productSearchService.search as any).mockResolvedValue({
      data: [makeVariant({ productName: 'Walkthrough Kurthi', sku: 'WALK-KURTHI-M' })],
    });

    act(() => { root.render(<ExchangeProductPicker {...baseProps} />); });
    setInputValue(searchInput(), 'kurthi');
    await flush();

    expect(container.textContent).toContain('Walkthrough Kurthi');
    expect(container.textContent).toContain('WALK-KURTHI-M');
  });

  it('does NOT crash when the API returns an HTML string (the SPA-fallback failure mode)', async () => {
    const htmlFallback = '<!doctype html><html><body><div id="root"></div></body></html>';
    (productSearchService.search as any).mockResolvedValue({ data: htmlFallback });

    act(() => { root.render(<ExchangeProductPicker {...baseProps} />); });

    expect(() => setInputValue(searchInput(), 'kurthi')).not.toThrow();
    await flush();

    // The page must still be alive and showing the search UI, not blank.
    expect(container.querySelector('input')).not.toBeNull();
    expect(container.textContent).toContain('No matching variants found.');
  });

  it('does NOT crash when the API returns a malformed object instead of an array', async () => {
    (productSearchService.search as any).mockResolvedValue({ data: { unexpected: true } });

    act(() => { root.render(<ExchangeProductPicker {...baseProps} />); });
    expect(() => setInputValue(searchInput(), 'kurthi')).not.toThrow();
    await flush();

    expect(container.querySelector('input')).not.toBeNull();
  });

  it('renders empty results safely with no matches', async () => {
    (productSearchService.search as any).mockResolvedValue({ data: [] });

    act(() => { root.render(<ExchangeProductPicker {...baseProps} />); });
    setInputValue(searchInput(), 'zzzznomatch');
    await flush();

    expect(container.textContent).toContain('No matching variants found.');
  });

  it('shows a graceful error message, not a crash, when the search call rejects', async () => {
    (productSearchService.search as any).mockRejectedValue(new Error('network error'));

    act(() => { root.render(<ExchangeProductPicker {...baseProps} />); });
    setInputValue(searchInput(), 'kurthi');
    await flush();

    expect(container.textContent).toContain('Failed to search products.');
  });

  it('selecting a valid (in-stock) replacement item still works', async () => {
    const variant = makeVariant({ quantityAvailable: 3 });
    (productSearchService.search as any).mockResolvedValue({ data: [variant] });
    const onVariantSelected = vi.fn();

    act(() => {
      root.render(<ExchangeProductPicker {...baseProps} onVariantSelected={onVariantSelected} />);
    });
    setInputValue(searchInput(), 'kurthi');
    await flush();

    const resultButton = Array.from(container.querySelectorAll('button')).find(
      b => b.textContent?.includes('Walkthrough Kurthi'),
    )!;
    expect(resultButton).toBeTruthy();
    act(() => { resultButton.click(); });

    expect(onVariantSelected).toHaveBeenCalledWith(variant);
  });

  it('does not allow selecting an out-of-stock variant', async () => {
    const outOfStock = makeVariant({ quantityAvailable: 0, productName: 'Sold Out Dress' });
    (productSearchService.search as any).mockResolvedValue({ data: [outOfStock] });
    const onVariantSelected = vi.fn();

    act(() => {
      root.render(<ExchangeProductPicker {...baseProps} onVariantSelected={onVariantSelected} />);
    });
    setInputValue(searchInput(), 'sold out');
    await flush();

    const resultButton = Array.from(container.querySelectorAll('button')).find(
      b => b.textContent?.includes('Sold Out Dress'),
    )!;
    expect(resultButton).toBeTruthy();
    expect(resultButton.hasAttribute('disabled')).toBe(true);
    act(() => { resultButton.click(); });

    expect(onVariantSelected).not.toHaveBeenCalled();
    expect(container.textContent).toContain('Out of stock — cannot use for exchange');
  });

  it('selecting a replacement item with a selling price fills in GST fields used by the preview (A03 GST-reconciliation fix)', async () => {
    const gstVariant = makeVariant({
      quantityAvailable: 2,
      sellingPrice: 1500,
      gstRate: 12,
      isTaxInclusive: false,
    });
    (productSearchService.search as any).mockResolvedValue({ data: [gstVariant] });
    const onVariantSelected = vi.fn();

    act(() => {
      root.render(<ExchangeProductPicker {...baseProps} onVariantSelected={onVariantSelected} />);
    });
    setInputValue(searchInput(), 'kurthi');
    await flush();

    const resultButton = Array.from(container.querySelectorAll('button')).find(
      b => b.textContent?.includes('Walkthrough Kurthi'),
    )!;
    act(() => { resultButton.click(); });

    // The full variant (including gstRate/isTaxInclusive) is handed back unchanged,
    // so ProcessExchangePage can price it GST-inclusive via calculateSale().
    expect(onVariantSelected).toHaveBeenCalledWith(gstVariant);
  });
});

describe('ExchangeProductPicker — GST-inclusive preview total (A03 GST-reconciliation fix)', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(() => {
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
  });

  afterEach(() => {
    act(() => { root.unmount(); });
    container.remove();
  });

  it('shows the GST-exclusive-priced selected variant total with GST included, not the bare selling price', () => {
    act(() => {
      root.render(
        <ExchangeProductPicker
          {...baseProps}
          selectedVariantId="pv-1"
          selectedVariantSku="WALK-KURTHI-M"
          selectedVariantName="Walkthrough Kurthi"
          selectedVariantPrice={1500}
          selectedVariantGstRate={12}
          selectedVariantIsTaxInclusive={false}
          replacementQuantity={1}
        />,
      );
    });

    // ₹1,500 @ 12% GST-exclusive -> ₹1,680.00 grand total, matching
    // ProcessExchangePage's own GST-inclusive difference summary.
    expect(container.textContent).toContain('Total (incl. GST): ₹1,680.00');
    expect(container.textContent).not.toContain('Total (incl. GST): ₹1,500.00');
  });

  it('does not re-add GST on top of an already tax-inclusive price', () => {
    act(() => {
      root.render(
        <ExchangeProductPicker
          {...baseProps}
          selectedVariantId="pv-2"
          selectedVariantSku="SKU-2"
          selectedVariantName="Inclusive Item"
          selectedVariantPrice={1680}
          selectedVariantGstRate={12}
          selectedVariantIsTaxInclusive={true}
          replacementQuantity={1}
        />,
      );
    });

    expect(container.textContent).toContain('Total (incl. GST): ₹1,680.00');
  });

  it('scales the GST-inclusive preview total with quantity', () => {
    act(() => {
      root.render(
        <ExchangeProductPicker
          {...baseProps}
          selectedVariantId="pv-1"
          selectedVariantSku="WALK-KURTHI-M"
          selectedVariantName="Walkthrough Kurthi"
          selectedVariantPrice={1500}
          selectedVariantGstRate={12}
          selectedVariantIsTaxInclusive={false}
          replacementQuantity={2}
        />,
      );
    });

    expect(container.textContent).toContain('Total (incl. GST): ₹3,360.00');
  });
});
