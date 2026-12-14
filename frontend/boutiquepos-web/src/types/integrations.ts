// Phase 10 — Commerce Integrations types

export type IntegrationProviderType = 'Shopify' | 'WooCommerce' | 'Razorpay' | 'WhatsApp';

export type ProductMappingSyncStatus = 'NotSynced' | 'Synced' | 'Failed';
export type SyncType = 'ProductSync' | 'InventorySync' | 'OrderImport';
export type SyncStatus = 'Success' | 'Failed' | 'PartialSuccess';
export type ExternalOrderImportStatus = 'Imported' | 'Reconciled' | 'Failed';
export type NotificationChannel = 'WhatsApp';
export type NotificationTriggerType = 'InvoiceCreated' | 'OrderImported';
export type NotificationStatus = 'Pending' | 'Sent' | 'Failed';

export interface IntegrationProvider {
  integrationProviderId: string;
  providerType: IntegrationProviderType;
  displayName: string;
  isEnabled: boolean;
  lastTestedAt: string | null;
  lastTestSucceeded: boolean | null;
  configuredCredentialKeys: string[];
}

export interface ConfigureProviderFormData {
  providerType: IntegrationProviderType;
  displayName: string;
  isEnabled: boolean;
  credentials: Record<string, string>;
}

export interface TestConnectionResult {
  success: boolean;
  message: string;
}

export interface ProductMapping {
  externalProductMappingId: string;
  productVariantId: string;
  productName: string;
  sku: string;
  externalProductId: string;
  externalVariantId: string;
  externalSku: string;
  syncStatus: ProductMappingSyncStatus;
  lastSyncedAt: string | null;
}

export interface CreateProductMappingFormData {
  productVariantId: string;
  externalProductId: string;
  externalVariantId: string;
  externalSku: string;
}

export interface UpdateProductMappingFormData {
  externalProductId: string;
  externalVariantId: string;
  externalSku: string;
}

export interface SyncRunResult {
  integrationSyncLogId: string;
  itemsProcessed: number;
  itemsFailed: number;
  summary: string;
}

export interface ExternalOrderListItem {
  externalOrderId: string;
  externalOrderNumber: string;
  providerDisplayName: string;
  orderedAt: string;
  customerName: string | null;
  totalAmount: number;
  currency: string;
  importStatus: ExternalOrderImportStatus;
  paymentReference: string | null;
  lineItemCount: number;
}

export interface ExternalOrderLineItem {
  externalProductId: string;
  externalVariantId: string;
  productVariantId: string | null;
  isMapped: boolean;
  quantity: number;
  unitPrice: number;
  lineTotal: number;
}

export interface ExternalOrderDetail {
  externalOrderId: string;
  externalOrderNumber: string;
  providerDisplayName: string;
  orderedAt: string;
  customerName: string | null;
  customerPhone: string | null;
  totalAmount: number;
  currency: string;
  importStatus: ExternalOrderImportStatus;
  paymentReference: string | null;
  items: ExternalOrderLineItem[];
}

export interface IntegrationSyncLogItem {
  integrationSyncLogId: string;
  providerDisplayName: string;
  syncType: SyncType;
  status: SyncStatus;
  startedAt: string;
  completedAt: string | null;
  itemsProcessed: number;
  itemsFailed: number;
  summary: string | null;
}

export interface IntegrationErrorLogItem {
  integrationErrorLogId: string;
  integrationSyncLogId: string | null;
  providerDisplayName: string;
  errorCode: string;
  errorMessage: string;
  entityReference: string | null;
  isRetryable: boolean;
  retryCount: number;
  resolvedAt: string | null;
  createdAt: string;
}

export interface NotificationQueueItem {
  notificationQueueId: string;
  channel: NotificationChannel;
  triggerType: NotificationTriggerType;
  recipientPhone: string;
  status: NotificationStatus;
  attemptCount: number;
  lastAttemptAt: string | null;
  createdAt: string;
}

export interface SyncLogSearchParams {
  providerId?: string;
  syncType?: SyncType;
  status?: SyncStatus;
}

export interface ErrorLogSearchParams {
  providerId?: string;
  isRetryable?: boolean;
  includeResolved?: boolean;
}

export interface ExternalOrderSearchParams {
  providerId?: string;
  status?: ExternalOrderImportStatus;
}
