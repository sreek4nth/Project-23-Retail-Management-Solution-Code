// W2 slice 8a/8b (NR-14): stock by place (shops and godowns) and stock transfers.
export type StockLocationKind = 'Shop' | 'Godown';

export interface StockPlace {
  kind: StockLocationKind;
  locationId: string;
  shopId: string;
  code: string;
  name: string;
  label: string;
  isDefault: boolean;
}

export interface StockAtPlaceRow {
  productVariantId: string;
  productName: string;
  sku: string;
  categoryName?: string; // ENH-31b
  brandName?: string | null;
  quantityHere: number;
  companyQuantity: number;
}

export interface StockFilterOption { id: string; name: string }

export interface StockAtPlace {
  place: StockPlace;
  items: StockAtPlaceRow[];
  totalCount: number;
  page: number;
  pageSize: number;
  // ENH-31b: every category and brand of active items, for the filter lists.
  categories?: StockFilterOption[];
  brands?: StockFilterOption[];
  hasItemsWithoutBrand?: boolean;
}

export interface StockTransferLine {
  lineNumber: number;
  productVariantId: string;
  productName: string;
  sku: string;
  quantity: number;
}

export interface StockTransfer {
  stockTransferId: string;
  transferNumber: string;
  fromKind: StockLocationKind;
  fromLocationId: string;
  fromLabel: string;
  toKind: StockLocationKind;
  toLocationId: string;
  toLabel: string;
  note?: string | null;
  createdByName?: string | null;
  postedAt: string;
  lines: StockTransferLine[];
  isReplay?: boolean;
}

export interface PostStockTransferRequest {
  fromKind: StockLocationKind;
  fromLocationId: string;
  toKind: StockLocationKind;
  toLocationId: string;
  note?: string;
  lines: { productVariantId: string; quantity: number }[];
}

// W2 slice 8c (NR-14, NR-15): stock counts and minimum stock per place.
export type StockCountStatus = 'Submitted' | 'Approved' | 'Rejected';

export interface StockCountLine {
  lineNumber: number;
  productVariantId: string;
  productName: string;
  sku: string;
  systemQuantity: number;
  countedQuantity: number;
  difference: number;
}

export interface StockCount {
  stockCountId: string;
  countNumber: string;
  kind: StockLocationKind;
  locationId: string;
  placeLabel: string;
  status: StockCountStatus;
  note?: string | null;
  countedByUserId: string;
  countedByName?: string | null;
  submittedAt: string;
  decidedByName?: string | null;
  decidedAt?: string | null;
  decisionNote?: string | null;
  lines: StockCountLine[];
}

export interface PlaceMinimumRow {
  productVariantId: string;
  productName: string;
  sku: string;
  minimumQuantity: number;
  quantityHere: number;
  shortBy: number;
}
