// W4 slice 6 (NR-03, NR-14; W4-01, W4-04): matches /api/deliveries. No prices or payment details on purpose.
export type DeliveryState = 'Pending' | 'Delivered' | 'Cancelled';

export interface DeliveryLine { saleItemId: string; productName: string; sku: string; quantity: number; unitCode: string | null }
export interface DeliveryEvent { kind: string; note: string | null; by: string; at: string }

export interface DeliveryTask {
  deliveryTaskId: string;
  taskNumber: string;
  invoiceNumber: string;
  issuingShop: string;
  issuingLegalEntity: string;
  issuingShopId: string;
  supplyingShop: string;
  supplyingPlace: string;
  supplyingShopId: string;
  state: DeliveryState;
  customerName: string | null;
  customerMobile: string | null;
  deliveryAddress: string | null;
  note: string | null;
  failedAttempts: number;
  lastFailureReason: string | null;
  createdAt: string;
  deliveredAt: string | null;
  receivedBy: string | null;
  cancelReason: string | null;
  canDeliver: boolean;
  canCancel: boolean;
  lines: DeliveryLine[];
  events: DeliveryEvent[];
}

export interface DeliverableLine { saleItemId: string; productName: string; sku: string; sold: number; onDeliveries: number; returned: number; remaining: number }
export interface DeliverableBill { saleId: string; invoiceNumber: string; issuingShopId: string; customerName: string | null; customerMobile: string | null; lines: DeliverableLine[] }
export interface DeliveryPlace { kind: 'Shop' | 'Godown'; locationId: string; shopId: string; label: string }

export interface CreateDeliveryInput {
  saleId: string;
  supplyingKind: 'Shop' | 'Godown';
  supplyingLocationId: string;
  lines: { saleItemId: string; quantity: number }[];
  customerName?: string;
  customerMobile?: string;
  deliveryAddress?: string;
  note?: string;
}
