// src/routes/AppRoutes.tsx
// Phase 8 — adds /suppliers and /suppliers/:supplierId routes.
// Phase 9 — adds /purchase-orders and /goods-receipts routes.
// Phase 10 — adds /integrations routes (providers, product mapping, imported orders, sync logs, notifications).

import { Routes, Route, Navigate } from 'react-router-dom';
import ProtectedRoute from '../components/ProtectedRoute';
import Layout from '../components/Layout';
import { ShopProvider } from '../shop/ShopContext';

// Phase 0 pages
import LoginPage from '../pages/LoginPage';
import DashboardPage from '../pages/DashboardPage';

// Phase 1 — Product Master
import CategoriesPage from '../pages/catalog/CategoriesPage';
import BrandsPage from '../pages/catalog/BrandsPage';
import UnitsPage from '../pages/catalog/UnitsPage';
import ProductsPage from '../pages/catalog/ProductsPage';
import ProductVariantsPage from '../pages/catalog/ProductVariantsPage';
import CatalogImportPage from '../pages/catalog/CatalogImportPage';

// Phase 2 — Inventory
import InventoryDashboardPage from '../pages/inventory/InventoryDashboardPage';
import StockEntryPage from '../pages/inventory/StockEntryPage';
import StockAdjustmentPage from '../pages/inventory/StockAdjustmentPage';
import InventoryLedgerPage from '../pages/inventory/InventoryLedgerPage';
import LowStockPage from '../pages/inventory/LowStockPage';
import StockByPlacePage from '../pages/stock/StockByPlacePage';
import DeliveriesPage from '../pages/deliveries/DeliveriesPage';
import ExceptionListPage from '../pages/exceptions/ExceptionListPage';
import PaintersPage from '../pages/commission/PaintersPage';
import BusinessReportsPage from '../pages/businessReports/BusinessReportsPage';
import BulkJobsPage from '../pages/bulk/BulkJobsPage';
import StockTransfersPage from '../pages/stock/StockTransfersPage';
import StockCountsPage from '../pages/stock/StockCountsPage';
import MinimumStockPage from '../pages/stock/MinimumStockPage';
import CurrentStockPage from '../pages/inventory/CurrentStockPage';
import InventoryValuationPage from '../pages/inventory/InventoryValuationPage';

// Phase 3 — Billing
import POSBillingPage from '../pages/billing/POSBillingPage';
// C4 P0-6 — cashier shift (open with float, blind close)
import MyShiftPage from '../pages/shifts/MyShiftPage';

// Phase 4 — Customer Management
import CustomersPage from '../pages/customers/CustomersPage';
import CustomerDetailPage from '../pages/customers/CustomerDetailPage';

// Phase 5 — Returns
import ReturnsDashboardPage from '../pages/returns/ReturnsDashboardPage';
import ProcessReturnPage    from '../pages/returns/ProcessReturnPage';
import ProcessExchangePage  from '../pages/returns/ProcessExchangePage';
import ReturnDetailPage     from '../pages/returns/ReturnDetailPage';
import ReturnHistoryPage    from '../pages/returns/ReturnHistoryPage';

// Phase 6 — Reports & Dashboard
import SalesReportPage       from '../pages/reports/SalesReportPage';
import InventoryReportsPage  from '../pages/reports/InventoryReportsPage';
import StockMovementPage     from '../pages/reports/StockMovementPage';
import ProductAnalyticsPage  from '../pages/reports/ProductAnalyticsPage';
import CustomerAnalyticsPage from '../pages/reports/CustomerAnalyticsPage';

// C4 follow-up — backend-only report/workflow screens (review Section C)
import MarginReportPage            from '../pages/reports/MarginReportPage';
import TaxHsnReportPage            from '../pages/reports/TaxHsnReportPage';
import CustomerBalancesReportPage  from '../pages/reports/CustomerBalancesReportPage';
import SupplierPayablesReportPage  from '../pages/reports/SupplierPayablesReportPage';
import InventoryValuationReportPage from '../pages/reports/InventoryValuationReportPage';
import DailyReconciliationPage     from '../pages/reconciliation/DailyReconciliationPage';
import DayBookPage                 from '../pages/reconciliation/DayBookPage';
import DamagedStockPage            from '../pages/inventory/DamagedStockPage';

// Phase 7 — GST, Printing, Audit
import GstSettingsPage   from '../pages/gst/GstSettingsPage';
import GstInvoicePage    from '../pages/gst/GstInvoicePage';
import HsnManagementPage from '../pages/hsn/HsnManagementPage';
import AuditLogPage      from '../pages/audit/AuditLogPage';
import ReceiptPrintPage  from '../pages/receipts/ReceiptPrintPage';
import TestPrintPage from '../pages/receipts/TestPrintPage';
// W1 slice 4b — Organisation admin
import OrganizationPage from '../pages/admin/OrganizationPage';
import StaffAccessPage from '../pages/admin/StaffAccessPage';
import SupportAccessPage from '../pages/admin/SupportAccessPage';
import BackupDiagnosticsPage from '../pages/admin/BackupDiagnosticsPage';
import OpeningImportPage from '../pages/openingImport/OpeningImportPage';
import AdminCentrePage from '../pages/admin/AdminCentrePage';
import DevicesPage from '../pages/devices/DevicesPage';
import ScannerTestPage from '../pages/devices/ScannerTestPage';
// W1 slice 4d — Settings
import SettingsPage from '../pages/settings/SettingsPage';

// Phase 8 — Supplier Management
import SuppliersPage      from '../pages/suppliers/SuppliersPage';
import SupplierDetailPage from '../pages/suppliers/SupplierDetailPage';

// Phase 9 — Purchase Orders
import PurchaseOrdersPage              from '../pages/purchaseOrders/PurchaseOrdersPage';
import PurchaseOrderFormPage           from '../pages/purchaseOrders/PurchaseOrderFormPage';
import PurchaseOrderDetailPage         from '../pages/purchaseOrders/PurchaseOrderDetailPage';
import PurchaseOrderReconciliationPage from '../pages/purchaseOrders/PurchaseOrderReconciliationPage';
import GoodsReceiptFormPage            from '../pages/purchaseOrders/GoodsReceiptFormPage';
import DirectPurchasePage              from '../pages/purchasing/DirectPurchasePage';   // W3 slice 2
import SupplierDocumentsPage           from '../pages/purchasing/SupplierDocumentsPage'; // W3 slice 5
import SupplierDocumentPage            from '../pages/purchasing/SupplierDocumentPage';  // W3 slice 5
import SupplierTemplatesPage           from '../pages/purchasing/SupplierTemplatesPage'; // W3 slice 6
import ExtractionProviderPage          from '../pages/settings/ExtractionProviderPage';  // W3 slice 9
import GoodsReceiptDetailPage          from '../pages/purchaseOrders/GoodsReceiptDetailPage';
import PostSupplierBillPage            from '../pages/suppliers/PostSupplierBillPage';
import SupplierBillCostingPage         from '../pages/suppliers/SupplierBillCostingPage';   // W3 slice 3

// Phase 10 — Commerce Integrations
import IntegrationSettingsPage from '../pages/integrations/IntegrationSettingsPage';
import ProviderConfigurePage   from '../pages/integrations/ProviderConfigurePage';
import ProductMappingPage      from '../pages/integrations/ProductMappingPage';
import ExternalOrdersPage      from '../pages/integrations/ExternalOrdersPage';
import ExternalOrderDetailPage from '../pages/integrations/ExternalOrderDetailPage';
import SyncLogsPage            from '../pages/integrations/SyncLogsPage';
import NotificationQueuePage   from '../pages/integrations/NotificationQueuePage';
import EstimatesPage           from '../pages/estimates/EstimatesPage';
import OperationsPage          from '../pages/operations/OperationsPage';
import EstimateEditorPage      from '../pages/estimates/EstimateEditorPage';
import EstimateDocumentPage    from '../pages/documents/EstimateDocumentPage';
import InvoiceDocumentPage     from '../pages/documents/InvoiceDocumentPage';

export default function AppRoutes() {
  return (
    <Routes>
      {/* Public */}
      <Route path="/login" element={<LoginPage />} />

      {/* Receipt print — no Layout wrapper (bare page for window.print()) */}
      <Route element={<ProtectedRoute />}>
        <Route path="/receipts/:saleId/print" element={<ReceiptPrintPage />} />
        {/* W5 slice 3: test print (sample marked "not a bill"; no menu chrome) */}
        <Route path="/print/test" element={<TestPrintPage />} />
        {/* W2 slice 9: A4 estimate and tax invoice for print / PDF (no menu chrome) */}
        <Route path="/estimates/:id/print" element={<EstimateDocumentPage />} />
        <Route path="/invoices/:saleId/document" element={<InvoiceDocumentPage />} />
        {/* W5.1-1: full-screen counter (no menu); same bill and checks as POS Billing */}
        <Route path="/counter" element={<ShopProvider><POSBillingPage counterMode /></ShopProvider>} />
      </Route>

      {/* Protected — wrapped in Layout */}
      <Route element={<ProtectedRoute />}>
        <Route element={<Layout />}>
          <Route path="/dashboard" element={<DashboardPage />} />

          {/* Phase 1 — Product Master */}
          <Route path="/catalog/categories" element={<CategoriesPage />} />
          <Route path="/catalog/brands" element={<BrandsPage />} />
          <Route path="/catalog/units" element={<UnitsPage />} />
          <Route path="/catalog/products" element={<ProductsPage />} />
          <Route path="/catalog/products/:productId/variants" element={<ProductVariantsPage />} />
          <Route path="/catalog/import" element={<CatalogImportPage />} />

          {/* Phase 2 — Inventory */}
          <Route path="/inventory" element={<InventoryDashboardPage />} />
          <Route path="/inventory/stock-entry" element={<StockEntryPage />} />
          <Route path="/inventory/adjustment" element={<StockAdjustmentPage />} />
          <Route path="/inventory/ledger" element={<InventoryLedgerPage />} />
          <Route path="/inventory/low-stock" element={<LowStockPage />} />
          {/* W2 slice 8a/8b: stock by place and stock transfers */}
          <Route path="/stock/by-place" element={<StockByPlacePage />} />
          <Route path="/deliveries" element={<DeliveriesPage />} />
          <Route path="/exceptions" element={<ExceptionListPage />} />
          <Route path="/painters" element={<PaintersPage />} />
          {/* W5 slice 2: business reports by shop / entity / group (owner/manager, as the API) */}
          <Route path="/business-reports" element={<BusinessReportsPage />} />
          {/* W5 slice 4: import / export job receipts (owner/manager, as the API) */}
          <Route path="/bulk-jobs" element={<BulkJobsPage />} />
          <Route path="/stock/transfers" element={<StockTransfersPage />} />
          {/* W2 slice 8c: stock count and minimum stock */}
          <Route path="/stock/counts" element={<StockCountsPage />} />
          <Route path="/stock/minimums" element={<MinimumStockPage />} />
          <Route path="/inventory/current-stock" element={<CurrentStockPage />} />
          <Route path="/inventory/valuation" element={<InventoryValuationPage />} />

          {/* Phase 3 — Billing */}
          <Route path="/billing/pos" element={<POSBillingPage />} />
          {/* W2 slice 6a: estimates */}
          <Route path="/estimates" element={<EstimatesPage />} />
          <Route path="/estimates/:id" element={<EstimateEditorPage />} />
          <Route path="/shifts/mine" element={<MyShiftPage />} />
          {/* W2 slice 7: operation status (W2-08) */}
          <Route path="/operations" element={<OperationsPage />} />

          {/* Phase 4 — Customer Management */}
          <Route path="/customers" element={<CustomersPage />} />
          <Route path="/customers/:customerId" element={<CustomerDetailPage />} />

          {/* Phase 5 — Returns
              IMPORTANT: static routes before :id to prevent route conflicts. */}
          <Route path="/returns"          element={<ReturnsDashboardPage />} />
          <Route path="/returns/process"  element={<ProcessReturnPage />} />
          <Route path="/returns/exchange" element={<ProcessExchangePage />} />
          <Route path="/returns/history"  element={<ReturnHistoryPage />} />
          <Route path="/returns/:id"      element={<ReturnDetailPage />} />

          {/* Phase 6 — Reports */}
          <Route path="/reports/sales"          element={<SalesReportPage />} />
          <Route path="/reports/inventory"      element={<InventoryReportsPage />} />
          <Route path="/reports/stock-movement" element={<StockMovementPage />} />
          <Route path="/reports/products"       element={<ProductAnalyticsPage />} />
          <Route path="/reports/customers"      element={<CustomerAnalyticsPage />} />

          {/* C4 follow-up — backend-only report/workflow screens */}
          <Route path="/reports/margin"            element={<MarginReportPage />} />
          <Route path="/reports/tax-hsn"            element={<TaxHsnReportPage />} />
          <Route path="/reports/customer-balances"  element={<CustomerBalancesReportPage />} />
          <Route path="/reports/supplier-payables"  element={<SupplierPayablesReportPage />} />
          <Route path="/reports/inventory-valuation" element={<InventoryValuationReportPage />} />
          <Route path="/reconciliation/daily"       element={<DailyReconciliationPage />} />
          <Route path="/daybook"                    element={<DayBookPage />} />
          <Route path="/inventory/damaged-stock"    element={<DamagedStockPage />} />

          {/* Phase 7 — GST & Production Readiness */}
          <Route path="/gst/settings"     element={<GstSettingsPage />} />
          <Route path="/gst/hsn"          element={<HsnManagementPage />} />
          <Route path="/invoices/:saleId" element={<GstInvoicePage />} />
          <Route path="/audit-log"        element={<AuditLogPage />} />
            {/* W1 slice 4b — Organisation admin */}
          <Route path="/admin/organization" element={<OrganizationPage />} />
            <Route path="/admin/staff-access" element={<StaffAccessPage />} />
            <Route path="/admin/support-access" element={<SupportAccessPage />} />
            {/* W5 slice 6: backup evidence and the redacted diagnostic file (owner, as the API) */}
            <Route path="/admin/backup" element={<BackupDiagnosticsPage />} />
            {/* W6-1a: opening data import (owner, as the API) */}
            <Route path="/admin/opening-import" element={<OpeningImportPage />} />
            {/* W5.1-3: unified admin centre (owner / manager; every tool checks its own permission) */}
            <Route path="/admin/centre" element={<AdminCentrePage />} />
            {/* W5.1-2a: scanner and printer profiles (owner / manager), scanner test (anyone; nothing is saved) */}
            <Route path="/admin/devices" element={<DevicesPage />} />
            <Route path="/devices/scanner-test" element={<ScannerTestPage />} />
             {/* W1 slice 4d — Settings */}
          <Route path="/settings" element={<SettingsPage />} />
          <Route path="/settings/extraction-provider" element={<ExtractionProviderPage />} />

          {/* Phase 8 — Supplier Management */}
          <Route path="/suppliers"                element={<SuppliersPage />} />
          <Route path="/suppliers/:supplierId"    element={<SupplierDetailPage />} />

          {/* Phase 9 — Purchase Orders
              IMPORTANT: static routes (/new) before :purchaseOrderId to prevent route conflicts. */}
          <Route path="/purchase-orders"                               element={<PurchaseOrdersPage />} />
          <Route path="/purchase-orders/new"                           element={<PurchaseOrderFormPage />} />
          <Route path="/purchase-orders/:purchaseOrderId"              element={<PurchaseOrderDetailPage />} />
          <Route path="/purchase-orders/:purchaseOrderId/edit"         element={<PurchaseOrderFormPage />} />
          <Route path="/purchase-orders/:purchaseOrderId/receive"      element={<GoodsReceiptFormPage />} />
          <Route path="/purchases/direct"                              element={<DirectPurchasePage />} />
          <Route path="/supplier-documents"                            element={<SupplierDocumentsPage />} />
          <Route path="/supplier-documents/templates"                  element={<SupplierTemplatesPage />} />
          <Route path="/supplier-documents/:documentId"                element={<SupplierDocumentPage />} />
          <Route path="/purchase-orders/:purchaseOrderId/reconciliation" element={<PurchaseOrderReconciliationPage />} />
          <Route path="/goods-receipts/:goodsReceiptId"                element={<GoodsReceiptDetailPage />} />
          <Route path="/goods-receipts/:goodsReceiptId/post-supplier-bill" element={<PostSupplierBillPage />} />
          <Route path="/supplier-bills/:supplierBillId/costing"         element={<SupplierBillCostingPage />} />

          {/* Phase 10 — Commerce Integrations
              IMPORTANT: static routes (/new, /orders, /sync-logs, /notifications) before
              :providerId to prevent route conflicts, same convention as Phase 9 above. */}
          <Route path="/integrations"                          element={<IntegrationSettingsPage />} />
          <Route path="/integrations/new"                      element={<ProviderConfigurePage />} />
          <Route path="/integrations/orders"                   element={<ExternalOrdersPage />} />
          <Route path="/integrations/orders/:externalOrderId"  element={<ExternalOrderDetailPage />} />
          <Route path="/integrations/sync-logs"                element={<SyncLogsPage />} />
          <Route path="/integrations/notifications"            element={<NotificationQueuePage />} />
          <Route path="/integrations/:providerId/configure"    element={<ProviderConfigurePage />} />
          <Route path="/integrations/:providerId/mappings"     element={<ProductMappingPage />} />
        </Route>
      </Route>

      {/* Default redirect */}
      <Route path="/" element={<Navigate to="/dashboard" replace />} />
      <Route path="*" element={<Navigate to="/dashboard" replace />} />
    </Routes>
  );
}
