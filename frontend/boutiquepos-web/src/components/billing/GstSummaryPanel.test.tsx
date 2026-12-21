import { describe, it, expect } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import GstSummaryPanel from './GstSummaryPanel';
import type { CartItem } from '../../types/billing';

// W2 slice 1 (GAP-W0-005): the Bill Summary must use each line's tax-inclusive flag,
// so a ₹2,400 tax-inclusive item shows ₹2,400 (not ₹2,832 = 2,400 + 18%).
const item = (isTaxInclusive: boolean): CartItem => ({
  productVariantId: 'v1',
  productName: 'Interior emulsion 4 L',
  sku: 'EMUL-4L',
  sellingPrice: 2400,
  gstRate: 18,
  quantityAvailable: 10,
  quantity: 1,
  isTaxInclusive,
});

describe('GstSummaryPanel', () => {
  it('shows the tax-inclusive price as the grand total', () => {
    const html = renderToStaticMarkup(<GstSummaryPanel items={[item(true)]} />);
    expect(html).toContain('₹2400.00');
    expect(html).not.toContain('₹2832.00');
  });

  it('adds GST on top for a tax-exclusive price', () => {
    const html = renderToStaticMarkup(<GstSummaryPanel items={[item(false)]} />);
    expect(html).toContain('₹2832.00');
  });
});
