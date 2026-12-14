// A03 GST-reconciliation fix (2026-12-03): regression tests for calculateSale().
//
// calculateSale() mirrors the backend SaleCalculator.CalculateSale exactly and is
// already used in production by POSBillingPage.tsx and GstSummaryPanel.tsx, but
// had zero existing test coverage. It is now also relied on by ProcessExchangePage
// and ExchangeProductPicker (the exchange-replacement GST fix), so this file pins
// its behavior for the cases that fix depends on: GST-exclusive, GST-inclusive,
// and zero-GST single-line pricing, with no discounts.
//
// Pure logic tests, no DOM - matches the existing suite convention
// (see paymentValidator.test.ts).

import { describe, it, expect } from 'vitest';
import { calculateSale } from './saleCalculator';
import type { SaleLineCalcInput } from './saleCalculator';

function line(overrides: Partial<SaleLineCalcInput> = {}): SaleLineCalcInput {
  return {
    productVariantId: 'pv-1',
    quantity: 1,
    unitPrice: 1500,
    gstRate: 12,
    taxInclusive: false,
    ...overrides,
  };
}

describe('calculateSale - GST-exclusive single line (A03 exchange scenario)', () => {
  it('computes the exact ₹1,500 @ 12% GST-exclusive case from the A03 report: net 1500.00, tax 180.00, grand total 1680.00', () => {
    const result = calculateSale([line({ unitPrice: 1500, gstRate: 12, taxInclusive: false })]);

    expect(result.lines).toHaveLength(1);
    expect(result.lines[0].taxableAmount).toBe(1500);
    expect(result.lines[0].gstAmount).toBe(180);
    expect(result.lines[0].lineTotal).toBe(1680);
    expect(result.taxableTotal).toBe(1500);
    expect(result.gstTotal).toBe(180);
    expect(result.grandTotal).toBe(1680);
  });

  it('scales with quantity', () => {
    const result = calculateSale([line({ unitPrice: 1500, gstRate: 12, taxInclusive: false, quantity: 2 })]);
    expect(result.grandTotal).toBe(3360);
  });
});

describe('calculateSale - GST-inclusive single line', () => {
  it('backs GST out of a tax-inclusive price instead of adding it on top', () => {
    // ₹1,680 inclusive of 12% GST -> net 1500.00, tax 180.00, grand total unchanged at 1680.00.
    const result = calculateSale([line({ unitPrice: 1680, gstRate: 12, taxInclusive: true })]);

    expect(result.lines[0].taxableAmount).toBe(1500);
    expect(result.lines[0].gstAmount).toBe(180);
    expect(result.grandTotal).toBe(1680);
  });
});

describe('calculateSale - zero-GST single line', () => {
  it('charges no tax when gstRate is 0', () => {
    const result = calculateSale([line({ unitPrice: 500, gstRate: 0, taxInclusive: false })]);

    expect(result.lines[0].gstAmount).toBe(0);
    expect(result.grandTotal).toBe(500);
  });

  it('charges no tax when gstRate is 0 even if marked tax-inclusive', () => {
    const result = calculateSale([line({ unitPrice: 500, gstRate: 0, taxInclusive: true })]);

    expect(result.lines[0].gstAmount).toBe(0);
    expect(result.grandTotal).toBe(500);
  });
});
