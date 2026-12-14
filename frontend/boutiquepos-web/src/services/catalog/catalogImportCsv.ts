// C3 - CSV parser for catalog bulk import.
// Kept out of the page component so it can be unit-tested without DOM.
// Header row must use snake_case names matching ImportRowInput fields.

import type { ImportRowInput } from '../../types/catalogImport';

const NUMERIC_FIELDS = new Set(['gst_rate', 'cost_price', 'selling_price', 'stock_quantity']);

export function parseCsvLine(line: string): string[] {
  const cells: string[] = [];
  let cell = '';
  let inQuotes = false;
  for (let i = 0; i < line.length; i++) {
    const ch = line[i];
    if (inQuotes) {
      if (ch === '"' && line[i + 1] === '"') { cell += '"'; i++; }
      else if (ch === '"') { inQuotes = false; }
      else { cell += ch; }
    } else {
      if (ch === '"') inQuotes = true;
      else if (ch === ',') { cells.push(cell); cell = ''; }
      else cell += ch;
    }
  }
  cells.push(cell);
  return cells;
}

export function parseCsv(text: string): ImportRowInput[] {
  const lines = text.split(/\r?\n/).filter(l => l.trim().length > 0);
  if (lines.length === 0) return [];
  const headers = parseCsvLine(lines[0]).map(h => h.trim().toLowerCase());
  const out: ImportRowInput[] = [];
  for (let i = 1; i < lines.length; i++) {
    const cells = parseCsvLine(lines[i]);
    const row: Record<string, unknown> = {};
    for (let j = 0; j < headers.length; j++) {
      const key = headers[j];
      const raw = (cells[j] ?? '').trim();
      if (raw === '') continue;
      if (NUMERIC_FIELDS.has(key)) {
        const n = Number(raw);
        row[key] = Number.isFinite(n) ? n : undefined;
      } else if (key === 'tax_inclusive') {
        row[key] = /^(true|1|yes)$/i.test(raw);
      } else {
        row[key] = raw;
      }
    }
    out.push({
      rowNumber: i,
      productCode: row.product_code as string | undefined,
      productName: row.product_name as string | undefined,
      categoryName: row.category_name as string | undefined,
      brandName: row.brand_name as string | undefined,
      hsnCode: row.hsn_code as string | undefined,
      gstRate: row.gst_rate as number | undefined,
      taxInclusive: row.tax_inclusive as boolean | undefined,
      sku: row.sku as string | undefined,
      size: row.size as string | undefined,
      color: row.color as string | undefined,
      costPrice: row.cost_price as number | undefined,
      sellingPrice: row.selling_price as number | undefined,
      barcode: row.barcode as string | undefined,
      stockQuantity: row.stock_quantity as number | undefined,
    });
  }
  return out;
}