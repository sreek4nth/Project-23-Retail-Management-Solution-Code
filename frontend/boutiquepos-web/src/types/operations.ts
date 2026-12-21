// W2 slice 7 (check W2-08): operation status view.
export type OperationStatus = 'Posted' | 'Failed' | 'Pending' | 'Uncertain';

export interface OperationItem {
  operationKey: string;
  operationType: string;
  typeName: string;
  status: OperationStatus;
  guidance: string;
  startedAt: string;
  lastAttemptAt: string;
  finishedAt?: string | null;
  attemptCount: number;
  correlationId?: string | null;
  httpStatus?: number | null;
  errorCode?: string | null;
  errorMessage?: string | null;
  userId: string;
  userName?: string | null;
  shopName?: string | null;
  counterName?: string | null;
  reference?: string | null;
  recordKind?: 'sale' | 'return' | 'purchaseReturn' | 'supplierPayment' | 'stockTransfer' | 'goodsReceipt' | 'supplierBill' | null;
  recordId?: string | null;
  approvals: string[];
}

export interface OperationsPage {
  items: OperationItem[];
  totalCount: number;
  page: number;
  pageSize: number;
}

export interface OperationFilters {
  from?: string;          // ISO (UTC)
  to?: string;            // ISO (UTC), exclusive
  status?: OperationStatus;
  operationType?: string;
  search?: string;        // operation key or correlation ID
  page?: number;
  pageSize?: number;
}
