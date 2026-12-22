// W2 slice 7 (check W2-08): operation status API.
import apiClient from '../../api/apiClient';
import type { OperationFilters, OperationsPage } from '../../types/operations';

export const OPERATION_TYPES: { value: string; label: string }[] = [
  { value: 'CompleteSale', label: 'Sale' },
  { value: 'ProcessReturn', label: 'Return' },
  { value: 'ProcessExchange', label: 'Exchange' },
  { value: 'PostPurchaseReturn', label: 'Purchase return' },
  { value: 'RecordSupplierPayment', label: 'Supplier payment' },
  { value: 'StockTransfer', label: 'Stock transfer' },
  { value: 'GoodsReceipt', label: 'Goods receipt' },
  { value: 'PostSupplierBill', label: 'Supplier bill' },
  { value: 'DirectPurchase', label: 'Direct purchase' },
  { value: 'SupplierCashDiscount', label: 'Supplier cash discount' },
  { value: 'SupplierCashDiscountReversal', label: 'Cash discount reversal' },
  // W4 slice 8
  { value: 'RecordExpense', label: 'Expense' },
  { value: 'CloseDayBook', label: 'DayBook close' },
  { value: 'CheckTender', label: 'UPI/card payment check' },
  { value: 'CreateDelivery', label: 'Delivery created' },
  { value: 'DeliveryStep', label: 'Delivery step' },
];

export const operationsService = {
  list: (filters: OperationFilters) => apiClient.get<OperationsPage>('/operations', { params: filters }),
};

// A local calendar day (yyyy-mm-dd) as a UTC range [from, to) for the server.
export function dayRange(fromDay?: string, toDay?: string): { from?: string; to?: string } {
  const start = (d: string) => new Date(`${d}T00:00:00`);
  const range: { from?: string; to?: string } = {};
  if (fromDay) range.from = start(fromDay).toISOString();
  if (toDay) {
    const end = start(toDay);
    end.setDate(end.getDate() + 1);
    range.to = end.toISOString();
  }
  return range;
}

// Where to open the record of a posted operation (null = no page for it).
export function recordLink(kind?: string | null, id?: string | null): string | null {
  if (!id) return null;
  if (kind === 'sale') return `/invoices/${id}`;
  if (kind === 'return') return `/returns/${id}`;
  if (kind === 'goodsReceipt') return `/goods-receipts/${id}`;
  if (kind === 'supplierBill') return `/supplier-bills/${id}/costing`;
  if (kind === 'supplierDocument') return `/supplier-documents/${id}`;   // W3 slice 5
  return null;
}
