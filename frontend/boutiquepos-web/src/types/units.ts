// W1 slice 6a: matches /api/units.
export interface Unit {
  id: string;
  code: string;
  name: string;
  decimalPlaces: number; // 0 to 3
  isActive: boolean;
}

export interface UnitFormData {
  code: string; // used only when creating; the code cannot change later
  name: string;
  decimalPlaces: number;
}

// W1 slice 6b: one unit of an item (GET /api/products/{productId}/variants/{variantId}/units).
export interface VariantUnit {
  id: string;
  unitId: string;
  code: string;
  name: string;
  decimalPlaces: number;
  factor: number; // base units in 1 of this unit; 1 for the base unit
  isBase: boolean;
}

// W7-4 (GAP-W7-003): one barcode of an item (GET /api/products/{productId}/variants/{variantId}/barcodes).
export interface VariantBarcode {
  id: string;
  barcode: string;
  unitId: string | null; // null = scans as 1 base unit
  unitCode: string | null;
  factor: number; // base units added by one scan
  note: string | null;
}

export interface VariantBarcodeInput {
  barcode: string;
  unitId: string | null;
  note: string | null;
}
