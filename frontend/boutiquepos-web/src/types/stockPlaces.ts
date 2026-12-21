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
  quantityHere: number;
  companyQuantity: number;
}

export interface StockAtPlace {
  place: StockPlace;
  items: StockAtPlaceRow[];
  totalCount: number;
  page: number;
  pageSize: number;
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
