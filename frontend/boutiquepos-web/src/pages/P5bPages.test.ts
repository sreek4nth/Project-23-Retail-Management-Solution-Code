// P5b (productization): reports, purchase details, administration, settings, GST, integrations and devices use the
// shared page head (ui-page, ui-title) of the design package's style, rebuilt here. Static check on the sources.
// Printed documents (A4 invoice/estimate, GST invoice, test print) and the login page are not part of this.
import { describe, it, expect } from 'vitest';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';

const pages = [
  'catalog/UnitsPage.tsx',
  'catalog/CatalogImportPage.tsx',
  'businessReports/BusinessReportsPage.tsx',
  'purchaseOrders/GoodsReceiptDetailPage.tsx',
  'purchaseOrders/PurchaseOrderDetailPage.tsx',
  'purchaseOrders/GoodsReceiptFormPage.tsx',
  'purchaseOrders/PurchaseOrderFormPage.tsx',
  'purchaseOrders/PurchaseOrderReconciliationPage.tsx',
  'hsn/HsnManagementPage.tsx',
  'admin/AdminCentrePage.tsx',
  'admin/SupportAccessPage.tsx',
  'admin/BackupDiagnosticsPage.tsx',
  'deliveries/DeliveriesPage.tsx',
  'bulk/BulkJobsPage.tsx',
  'audit/AuditLogPage.tsx',
  'estimates/EstimatesPage.tsx',
  'estimates/EstimateEditorPage.tsx',
  'exceptions/ExceptionListPage.tsx',
  'settings/ExtractionProviderPage.tsx',
  'gst/GstSettingsPage.tsx',
  'operations/OperationsPage.tsx',
  'suppliers/SupplierBillCostingPage.tsx',
  'suppliers/PostSupplierBillPage.tsx',
  'purchasing/SupplierDocumentPage.tsx',
  'purchasing/SupplierTemplatesPage.tsx',
  'integrations/IntegrationSettingsPage.tsx',
  'integrations/ExternalOrdersPage.tsx',
  'integrations/ProviderConfigurePage.tsx',
  'integrations/ExternalOrderDetailPage.tsx',
  'integrations/SyncLogsPage.tsx',
  'integrations/NotificationQueuePage.tsx',
  'integrations/ProductMappingPage.tsx',
  'reports/SalesReportPage.tsx',
  'reports/InventoryReportsPage.tsx',
  'reports/TaxHsnReportPage.tsx',
  'reports/StockMovementPage.tsx',
  'reports/ProductAnalyticsPage.tsx',
  'reports/InventoryValuationReportPage.tsx',
  'reports/MarginReportPage.tsx',
  'reports/SupplierPayablesReportPage.tsx',
  'reports/CustomerBalancesReportPage.tsx',
  'reports/CustomerAnalyticsPage.tsx',
  'devices/DevicesPage.tsx',
  'devices/ScannerTestPage.tsx',
];

describe('P5b page heads', () => {
  for (const p of pages) {
    it(p, () => {
      const src = readFileSync(join(__dirname, p), 'utf8');
      expect(src).toMatch(/className="ui-page/);
      expect(src).toContain('ui-title');
      expect(src).not.toMatch(/margin: '0 auto'/);
      expect(src).not.toMatch(/[\u{1F300}-\u{1FAFF}]|[\u2705\u26A0]/u);
    });
  }
});
