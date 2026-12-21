// W2 slice 6a (NR-08, NR-09): estimates. Prices are set by the server.
export type EstimateStatus = 'Draft' | 'PartlyConverted' | 'Converted' | 'Cancelled';

export interface EstimateLineInput {
  productVariantId: string;
  quantity: number;          // base unit
  unitId?: string;
  enteredQuantity?: number;  // in unitId
  rateSlot?: number;
}

export interface EstimateLine {
  lineId: string;
  lineNumber: number;
  productVariantId: string;
  productId: string;
  productName: string;
  sku: string;
  hsnCode?: string | null;
  quantity: number;
  unitPrice: number;
  rateSlot?: number | null;
  rateName?: string | null;
  unitId?: string | null;
  enteredUnitCode?: string | null;
  enteredUnitFactor?: number | null;
  enteredQuantity?: number | null;
  gstRate: number;
  taxInclusive: boolean;
  taxableAmount: number;
  gstAmount: number;
  lineTotal: number;
  convertedSaleId?: string | null;
  // W2 slice 6b: invoice number of the bill this line went to.
  convertedInvoiceNumber?: string | null;
}

export interface Estimate {
  estimateId: string;
  estimateNumber: string;
  status: EstimateStatus;
  shopId?: string | null;
  originEstimateId?: string | null;
  originEstimateNumber?: string | null;
  customerName?: string | null;
  customerPhone?: string | null;
  notes?: string | null;
  subTotal: number;
  taxableTotal: number;
  gstTotal: number;
  grandTotal: number;
  version: number;
  createdAt: string;
  updatedAt?: string | null;
  lines: EstimateLine[];
  // W2 slice 9: issuer details for the printed / PDF estimate (set when one estimate is read).
  sellerName?: string | null;
  sellerGstin?: string | null;
  shopLabel?: string | null;
}

export interface SaveEstimateRequest {
  expectedVersion?: number;
  shopId?: string;
  customerName?: string;
  customerPhone?: string;
  notes?: string;
  lines: EstimateLineInput[];
}

export interface EstimateListItem {
  estimateId: string;
  estimateNumber: string;
  status: EstimateStatus;
  customerName?: string | null;
  originEstimateNumber?: string | null;
  lineCount: number;
  grandTotal: number;
  createdAt: string;
}

export interface PagedEstimates {
  items: EstimateListItem[];
  totalCount: number;
  page: number;
  pageSize: number;
}
