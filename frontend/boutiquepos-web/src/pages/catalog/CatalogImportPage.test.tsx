// C3 - Catalog bulk import: pure-logic tests.
// Matches the existing suite convention (POSBillingPage.*.test.tsx): tests
// exercise the branch logic and parsing directly, without @testing-library/react.
// The CSV parser is extracted to services/catalog/catalogImportCsv.ts precisely
// so it can be tested without a DOM.

import { describe, it, expect } from 'vitest';
import { parseCsv, parseCsvLine } from '../../services/catalog/catalogImportCsv';
import type {
  ImportRowInput,
  ImportPreviewResponse,
  ImportCommitOutcome,
} from '../../types/catalogImport';

// Mirror of the canCommit derivation from CatalogImportPage.tsx.
// Kept in sync manually - if the page logic changes, this must too.
function canCommit(args: {
  preview: ImportPreviewResponse | null;
  committing: boolean;
  committed: unknown;
}): boolean {
  const validCount = args.preview?.validRows ?? 0;
  return args.preview !== null && validCount > 0 && !args.committing && !args.committed;
}

// Mirror of the commitOutcomeStyle mapping from CatalogImportPage.tsx.
const COMMIT_OUTCOME_COLOR: Record<ImportCommitOutcome, string> = {
  Imported: '#1a7f37',
  AlreadyImported: 'var(--rs-neutral-600)',
  SkippedInvalid: 'var(--rs-danger)',
  Conflict: '#a8071a',
};

const HEADER = 'product_code,product_name,category_name,sku,gst_rate,cost_price,selling_price,stock_quantity,tax_inclusive';

describe('catalogImportCsv - parseCsvLine', () => {
  it('splits comma-separated cells', () => {
    expect(parseCsvLine('a,b,c')).toEqual(['a', 'b', 'c']);
  });

  it('honours quoted cells containing commas', () => {
    expect(parseCsvLine('"a,b",c')).toEqual(['a,b', 'c']);
  });

  it('unescapes doubled quotes inside a quoted cell', () => {
    expect(parseCsvLine('"He said ""hi""",x')).toEqual(['He said "hi"', 'x']);
  });
});

describe('catalogImportCsv - parseCsv', () => {
  it('parses one valid row into a typed ImportRowInput', () => {
    const csv = [
      HEADER,
      'PC-A,Product A,Cat-A,SKU-A,5,100,150,5,false',
    ].join('\n');
    const rows = parseCsv(csv);
    expect(rows).toHaveLength(1);
    const r = rows[0] as ImportRowInput;
    expect(r.rowNumber).toBe(1);
    expect(r.productCode).toBe('PC-A');
    expect(r.productName).toBe('Product A');
    expect(r.categoryName).toBe('Cat-A');
    expect(r.sku).toBe('SKU-A');
    expect(r.gstRate).toBe(5);
    expect(r.costPrice).toBe(100);
    expect(r.sellingPrice).toBe(150);
    expect(r.stockQuantity).toBe(5);
    expect(r.taxInclusive).toBe(false);
  });

  it('coerces numeric fields and leaves blank stock_quantity undefined', () => {
    const csv = [
      HEADER,
      'PC-B,Product B,Cat-B,SKU-B,5,100,150,,false',
    ].join('\n');
    const r = parseCsv(csv)[0];
    expect(r.sellingPrice).toBe(150);
    expect(r.stockQuantity).toBeUndefined();
  });

  it('coerces tax_inclusive variants to boolean', () => {
    const csv = [
      HEADER,
      'PC-T,Product T,Cat-T,SKU-T,5,100,150,1,true',
      'PC-F,Product F,Cat-F,SKU-F,5,100,150,1,0',
      'PC-Y,Product Y,Cat-Y,SKU-Y,5,100,150,1,yes',
      'PC-N,Product N,Cat-N,SKU-N,5,100,150,1,no',
    ].join('\n');
    const rows = parseCsv(csv);
    expect(rows[0].taxInclusive).toBe(true);
    expect(rows[1].taxInclusive).toBe(false);
    expect(rows[2].taxInclusive).toBe(true);
    expect(rows[3].taxInclusive).toBe(false);
  });

  it('returns empty array for header-only input and handles trailing newlines', () => {
    expect(parseCsv(HEADER)).toEqual([]);
    expect(parseCsv(HEADER + '\n')).toEqual([]);
    expect(parseCsv(HEADER + '\n\n')).toEqual([]);
  });

  it('preserves quoting through a full-row parse', () => {
    const csv = [
      HEADER,
      '"PC,1",Product 1,Cat,SKU-1,5,100,150,,false',
    ].join('\n');
    const r = parseCsv(csv)[0];
    expect(r.productCode).toBe('PC,1');
  });
});

describe('CatalogImportPage - canCommit derivation', () => {
  const okPreview: ImportPreviewResponse = {
    previewBatchId: 'b1',
    batchHash: 'h1',
    totalRows: 2,
    validRows: 2,
    invalidRows: 0,
    duplicateInFileRows: 0,
    duplicateInDbRows: 0,
    rows: [],
  };
  const zeroValidPreview: ImportPreviewResponse = { ...okPreview, validRows: 0, invalidRows: 2 };

  it('is false when preview is null', () => {
    expect(canCommit({ preview: null, committing: false, committed: null })).toBe(false);
  });

  it('is false when zero valid rows', () => {
    expect(canCommit({ preview: zeroValidPreview, committing: false, committed: null })).toBe(false);
  });

  it('is false while committing', () => {
    expect(canCommit({ preview: okPreview, committing: true, committed: null })).toBe(false);
  });

  it('is false once committed', () => {
    expect(canCommit({ preview: okPreview, committing: false, committed: {} })).toBe(false);
  });

  it('is true when preview has valid rows, not committing, not committed', () => {
    expect(canCommit({ preview: okPreview, committing: false, committed: null })).toBe(true);
  });
});

describe('CatalogImportPage - commit outcome color mapping', () => {
  it('uses a distinct color for Conflict (DEF-C3-04)', () => {
    const conflictColor = COMMIT_OUTCOME_COLOR.Conflict;
    const otherColors = [
      COMMIT_OUTCOME_COLOR.Imported,
      COMMIT_OUTCOME_COLOR.AlreadyImported,
      COMMIT_OUTCOME_COLOR.SkippedInvalid,
    ];
    expect(otherColors).not.toContain(conflictColor);
  });

  it('covers every declared ImportCommitOutcome value', () => {
    const allOutcomes: ImportCommitOutcome[] = ['Imported', 'AlreadyImported', 'SkippedInvalid', 'Conflict'];
    for (const o of allOutcomes) {
      expect(COMMIT_OUTCOME_COLOR[o]).toBeTruthy();
    }
  });
});