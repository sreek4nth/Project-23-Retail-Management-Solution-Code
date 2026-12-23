// C3 — Catalog bulk import types.
// Mirrors backend BoutiquePOS.Application.Features.Catalog.Import
// (ImportPreview_Handler.cs / ImportCommit_Handler.cs).

// Preview (POST /api/catalog/import/preview)
export type ImportRowStatus = 'Valid' | 'Invalid' | 'DuplicateInFile' | 'DuplicateInDb';

export interface ImportRowInput {
  rowNumber: number;
  productCode?: string;
  productName?: string;
  categoryName?: string;
  brandName?: string;
  hsnCode?: string;
  gstRate?: number;
  taxInclusive?: boolean;
  sku?: string;
  size?: string;
  color?: string;
  costPrice?: number;
  sellingPrice?: number;
  barcode?: string;
  stockQuantity?: number;
}

export interface ImportPreviewRow {
  rowNumber: number;
  status: ImportRowStatus;
  sku?: string;
  productCode?: string;
  errors: string[];
}

export interface ImportPreviewResponse {
  previewBatchId: string;
  batchHash: string;
  totalRows: number;
  validRows: number;
  invalidRows: number;
  duplicateInFileRows: number;
  duplicateInDbRows: number;
  rows: ImportPreviewRow[];
}

// Commit (POST /api/catalog/import/commit)
export type ImportCommitOutcome =
  | 'Imported'
  | 'AlreadyImported'
  | 'SkippedInvalid'
  | 'Conflict';  // DEF-C3-04

export interface ImportCommitRowResult {
  rowNumber: number;
  outcome: ImportCommitOutcome;
  sku?: string;
  productCode?: string;
  // Populated only when outcome === 'Conflict'. Names the differing fields
  // (e.g. "selling_price"). Empty for all other outcomes.
  notes: string[];
}

export interface ImportCommitResponse {
  previewBatchId: string;
  totalRows: number;
  importedRows: number;
  alreadyImportedRows: number;
  skippedInvalidRows: number;
  conflictRows: number;
  rows: ImportCommitRowResult[];
  // W5 slice 4: the bulk job receipt.
  jobId?: string;
  durationMs?: number;
  rejectedRows?: number;
}

// W5 slice 4 (W5-04): bulk job receipts (GET /api/bulk-jobs).
export interface BulkJobItem {
  jobId: string;
  kind: 'CatalogImport' | 'CatalogExport';
  status: 'Completed' | 'Failed';
  requestedBy: string;
  startedAt: string;
  finishedAt: string;
  durationMs: number;
  totalRows: number;
  importedRows: number;
  alreadyImportedRows: number;
  conflictRows: number;
  rejectedRows: number;
  exportedRows: number;
  fileName: string | null;
  scopeLabel: string;
  error: string | null;
}

export interface BulkRejection {
  rowNumber: number;
  sku: string | null;
  productCode: string | null;
  reason: string;
}

export interface BulkJobDetail extends BulkJobItem {
  rejections: BulkRejection[];
}

export interface ImportCommitRequest {
  previewBatchId: string;
  batchHash: string;
  fileName?: string;
  rows: ImportRowInput[];
}