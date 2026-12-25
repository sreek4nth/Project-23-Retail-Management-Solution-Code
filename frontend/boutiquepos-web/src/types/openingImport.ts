// W6-1a (W6-01): opening data import of customers, suppliers and opening dues (owner only).
export type OpeningImportKind = 'Customers' | 'Suppliers' | 'CustomerDues' | 'SupplierDues' | 'OpeningStock';
export type OpeningRowStatus = 'New' | 'AlreadyImported' | 'Conflict' | 'Invalid' | 'DuplicateInFile';

export interface OpeningRowInput {
  rowNumber: number;
  name?: string;
  mobile?: string;
  email?: string;
  address?: string;
  contactPerson?: string;
  gstin?: string;
  city?: string;
  state?: string;
  pincode?: string;
  supplierCode?: string;
  shopCode?: string;
  amount?: number;
  asOfDate?: string; // yyyy-MM-dd
  reference?: string;
  // W6-1b opening stock
  sku?: string;
  godownCode?: string;
  quantity?: number;
  unitCost?: number;
}

export interface OpeningRowResult {
  rowNumber: number;
  status: OpeningRowStatus;
  key: string;
  name?: string | null;
  entityName?: string | null;
  amount?: number | null;
  messages: string[];
}

export interface OpeningEntityTotal {
  legalEntityId?: string | null;
  entityName: string;
  newRows: number;
  newAmount: number;
  alreadyImportedRows: number;
  alreadyImportedAmount: number;
}

export interface OpeningPreview {
  kind: OpeningImportKind;
  batchHash: string;
  totalRows: number;
  newRows: number;
  alreadyImportedRows: number;
  conflictRows: number;
  invalidRows: number;
  duplicateRows: number;
  entityTotals: OpeningEntityTotal[];
  rows: OpeningRowResult[];
}

export interface OpeningImportReceipt extends OpeningPreview {
  jobId: string;
  importedRows: number;
  rejectedRows: number;
  durationMs: number;
}
