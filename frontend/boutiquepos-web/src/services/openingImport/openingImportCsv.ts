// W6-1a: CSV of opening data. Header names are snake_case (see COLUMNS); unknown columns are ignored.
// Amounts are plain numbers (no commas); dates are yyyy-mm-dd or dd-mm-yyyy / dd/mm/yyyy.
import { parseCsvLine } from '../catalog/catalogImportCsv';
import type { OpeningImportKind, OpeningRowInput } from '../../types/openingImport';

export const COLUMNS: Record<OpeningImportKind, string[]> = {
  Customers: ['name', 'mobile', 'email', 'address'],
  Suppliers: ['name', 'gstin', 'mobile', 'email', 'contact_person', 'address', 'city', 'state', 'pincode'],
  CustomerDues: ['mobile', 'shop_code', 'amount', 'as_of_date', 'reference'],
  SupplierDues: ['supplier_code', 'gstin', 'name', 'shop_code', 'amount', 'as_of_date', 'reference'],
  OpeningStock: ['sku', 'shop_code', 'godown_code', 'quantity', 'unit_cost', 'as_of_date', 'reference'],
};

const NUMBER_FIELDS = new Set<keyof OpeningRowInput>(['amount', 'quantity', 'unitCost']);

const FIELD: Record<string, keyof OpeningRowInput> = {
  name: 'name', mobile: 'mobile', phone: 'mobile', email: 'email', address: 'address', contact_person: 'contactPerson',
  gstin: 'gstin', city: 'city', state: 'state', pincode: 'pincode', supplier_code: 'supplierCode', shop_code: 'shopCode',
  amount: 'amount', as_of_date: 'asOfDate', reference: 'reference',
  sku: 'sku', godown_code: 'godownCode', quantity: 'quantity', unit_cost: 'unitCost',
};

/** yyyy-mm-dd stays; dd-mm-yyyy or dd/mm/yyyy becomes yyyy-mm-dd; anything else is sent as typed (the server refuses it). */
export function normaliseDate(raw: string): string {
  const m = /^(\d{1,2})[-/](\d{1,2})[-/](\d{4})$/.exec(raw);
  return m ? `${m[3]}-${m[2].padStart(2, '0')}-${m[1].padStart(2, '0')}` : raw;
}

export function parseOpeningCsv(text: string): { rows: OpeningRowInput[]; badAmountRows: number[] } {
  const lines = text.replace(/^\uFEFF/, '').split(/\r?\n/).filter((l) => l.trim().length > 0);
  if (lines.length === 0) return { rows: [], badAmountRows: [] };
  const headers = parseCsvLine(lines[0]).map((h) => h.trim().toLowerCase().replace(/\s+/g, '_'));
  const rows: OpeningRowInput[] = [];
  const badAmountRows: number[] = [];
  for (let i = 1; i < lines.length; i++) {
    const cells = parseCsvLine(lines[i]);
    const row: OpeningRowInput = { rowNumber: i };
    headers.forEach((h, j) => {
      const field = FIELD[h];
      const raw = (cells[j] ?? '').trim();
      if (!field || raw === '') return;
      if (NUMBER_FIELDS.has(field)) {
        const n = Number(raw);
        if (Number.isFinite(n)) (row as unknown as Record<string, number>)[field] = n;
        else if (!badAmountRows.includes(i)) badAmountRows.push(i);
      } else if (field === 'asOfDate') {
        row.asOfDate = normaliseDate(raw);
      } else {
        (row as unknown as Record<string, string>)[field] = raw;
      }
    });
    rows.push(row);
  }
  return { rows, badAmountRows };
}
