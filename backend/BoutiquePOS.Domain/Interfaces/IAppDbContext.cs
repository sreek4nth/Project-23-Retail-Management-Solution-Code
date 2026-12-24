using Microsoft.EntityFrameworkCore.Infrastructure;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Entities.Inventory;
using Microsoft.EntityFrameworkCore;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Entities.Integrations;
using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Entities.Settings;

namespace BoutiquePOS.Domain.Interfaces;

public interface IAppDbContext
{
    // Phase 0 ? Foundation
    DbSet<Tenant> Tenants { get; }
    DbSet<User> Users { get; }

    // Phase 1 ? Product Master
    DbSet<Category> Categories { get; }
    DbSet<Brand> Brands { get; }
    DbSet<Product> Products { get; }
    DbSet<ProductVariant> ProductVariants { get; }
    DbSet<ProductVariantBarcode> ProductVariantBarcodes { get; }

    // Phase 2 ? Inventory Management
    DbSet<InventoryStock> InventoryStocks { get; }
    DbSet<StockEntry> StockEntries { get; }
    DbSet<StockAdjustment> StockAdjustments { get; }
    DbSet<InventoryLedger> InventoryLedger { get; }
    DbSet<StockCostLayer> StockCostLayers { get; }
    DbSet<LowStockConfiguration> LowStockConfigurations { get; }

    // Phase 3 ? Billing
    DbSet<BoutiquePOS.Domain.Entities.Billing.InvoiceSeries> InvoiceSeries { get; }
    DbSet<BoutiquePOS.Domain.Entities.Billing.PostedOperation> PostedOperations { get; }
    DbSet<BoutiquePOS.Domain.Entities.Billing.Sale> Sales { get; }
    DbSet<BoutiquePOS.Domain.Entities.Billing.SaleItem> SaleItems { get; }
    DbSet<BoutiquePOS.Domain.Entities.Billing.SaleVoid> SaleVoids { get; }
    DbSet<BoutiquePOS.Domain.Entities.Billing.Payment> Payments { get; }
    DbSet<BoutiquePOS.Domain.Entities.Billing.PaymentSplit> PaymentSplits { get; }
    DbSet<BoutiquePOS.Domain.Entities.Billing.ApprovalToken> ApprovalTokens { get; }
    DbSet<BoutiquePOS.Domain.Entities.Billing.Invoice> Invoices { get; }
    DbSet<BoutiquePOS.Domain.Entities.Billing.SalesInventoryMovement> SalesInventoryMovements { get; }
    
    // C2: Durable Drafts
    DbSet<BoutiquePOS.Domain.Entities.Billing.SaleDraft> SaleDrafts { get; }

    // Phase 4 ? Customer Management
    DbSet<BoutiquePOS.Domain.Entities.Customer.Customer> Customers { get; }

    // Phase 5 ? Returns
    DbSet<BoutiquePOS.Domain.Entities.Returns.SaleReturn> SaleReturns { get; }
    DbSet<BoutiquePOS.Domain.Entities.Returns.SaleReturnItem> SaleReturnItems { get; }
    DbSet<BoutiquePOS.Domain.Entities.Returns.ExchangeTransaction> ExchangeTransactions { get; }
    DbSet<BoutiquePOS.Domain.Entities.Returns.RefundTransaction> RefundTransactions { get; }
    DbSet<BoutiquePOS.Domain.Entities.Returns.ReturnLedger> ReturnLedger { get; }
    DbSet<BoutiquePOS.Domain.Entities.Returns.RefundReservation> RefundReservations { get; }

    // Phase 7 ? GST, Printing, Audit
    DbSet<BoutiquePOS.Domain.Entities.Tax.GstConfiguration>     GstConfigurations  { get; }
    DbSet<BoutiquePOS.Domain.Entities.Tax.HsnCode>              HsnCodes           { get; }
    DbSet<BoutiquePOS.Domain.Entities.Tax.ProductTaxMapping>    ProductTaxMappings { get; }
    DbSet<BoutiquePOS.Domain.Entities.Printing.InvoicePrintLog> InvoicePrintLogs   { get; }
    DbSet<BoutiquePOS.Domain.Entities.Audit.AuditLog>           AuditLogs          { get; }

    // Phase 8 ? Supplier Management
    DbSet<BoutiquePOS.Domain.Entities.Supplier.Supplier>        Suppliers          { get; }
    DbSet<BoutiquePOS.Domain.Entities.Supplier.SupplierContact> SupplierContacts   { get; }

    // Phase 9 ? Purchase Orders
    DbSet<PurchaseOrder> PurchaseOrders { get; }
    DbSet<PurchaseOrderLineItem> PurchaseOrderLineItems { get; }
    DbSet<GoodsReceipt> GoodsReceipts { get; }
    DbSet<GoodsReceiptLineItem> GoodsReceiptLineItems { get; }

    // C4 Phase C - supplier bills, AP ledger, purchase returns
    DbSet<SupplierBill> SupplierBills { get; }
    DbSet<SupplierBillLineItem> SupplierBillLineItems { get; }
    DbSet<SupplierPayment> SupplierPayments { get; }
    DbSet<PurchaseReturn> PurchaseReturns { get; }
    DbSet<PurchaseReturnLineItem> PurchaseReturnLineItems { get; }
    DbSet<SupplierLedger> SupplierLedgers { get; }

    // Phase 10 ? Commerce Integrations
    DbSet<IntegrationProvider>     IntegrationProviders     { get; }
    DbSet<IntegrationCredential>   IntegrationCredentials   { get; }
    DbSet<IntegrationMapping>      IntegrationMappings      { get; }
    DbSet<ExternalProductMapping>  ExternalProductMappings  { get; }
    DbSet<ExternalOrder>           ExternalOrders           { get; }
    DbSet<ExternalOrderItem>       ExternalOrderItems       { get; }
    DbSet<IntegrationSyncLog>      IntegrationSyncLogs      { get; }
    DbSet<IntegrationErrorLog>     IntegrationErrorLogs     { get; }
    DbSet<NotificationQueue>       NotificationQueue        { get; }

    // C4 Phase D - customer credit, store credit, collections
    DbSet<CustomerLedger>          CustomerLedgers          { get; }
    DbSet<StoreCreditLedger>       StoreCreditLedgers       { get; }
    DbSet<StoreCreditAccount>      StoreCreditAccounts      { get; }
    DbSet<CreditLimitApproval>     CreditLimitApprovals     { get; }
    DbSet<CustomerCollection>      CustomerCollections      { get; }
    DbSet<CustomerCollectionAllocation> CustomerCollectionAllocations { get; }

    // C4 Phase E - shifts, cash close, business day, variance, reopen
    DbSet<ShopConfiguration>       ShopConfigurations       { get; }
    DbSet<Shift>                    Shifts                   { get; }
    DbSet<CashMovement>             CashMovements            { get; }
    DbSet<ShiftClose>               ShiftCloses              { get; }
    
    // W1 NR-01 - organisation scope
    DbSet<LegalEntity>              LegalEntities            { get; }
    DbSet<Shop>                     Shops                    { get; }
    DbSet<Godown>                   Godowns                  { get; }
    DbSet<Counter>                  Counters                 { get; }
    DbSet<UserShopGrant>            UserShopGrants           { get; }
    
    // W1 NR-22 - versioned configuration
    DbSet<ConfigurationValue>       ConfigurationValues      { get; }

    // W1 NR-05 - units
    DbSet<UnitOfMeasure>            UnitsOfMeasure           { get; }
    DbSet<ProductVariantUnit>       ProductVariantUnits      { get; }

    // W1 NR-06/NR-07 - rates
    DbSet<VariantRate>              VariantRates             { get; }
    DbSet<VariantRateChange>        VariantRateChanges       { get; }

    // W1 ADM-20/OPS-21 - support access
    DbSet<SupportAccessGrant>       SupportAccessGrants      { get; }

    // W2 NR-08/NR-09 - estimates
    DbSet<BoutiquePOS.Domain.Entities.Estimates.Estimate>     Estimates     { get; }
    DbSet<BoutiquePOS.Domain.Entities.Estimates.EstimateLine> EstimateLines { get; }
    // W2 slice 7: operation status (check W2-08)
    DbSet<BoutiquePOS.Domain.Entities.Operations.OperationAttempt> OperationAttempts { get; }
    // W2 slice 8a/8b: stock by place and stock transfers (NR-14)
    DbSet<LocationStock> LocationStocks { get; }
    DbSet<LocationStockMovement> LocationStockMovements { get; }
    DbSet<DeliveryTask> DeliveryTasks { get; }               // W4 slice 6
    DbSet<DeliveryTaskLine> DeliveryTaskLines { get; }       // W4 slice 6
    DbSet<DeliveryTaskEvent> DeliveryTaskEvents { get; }     // W4 slice 6
    DbSet<StockTransfer> StockTransfers { get; }
    DbSet<StockTransferLine> StockTransferLines { get; }
    // W2 slice 8c: stock counts and minimum stock per place (NR-14, NR-15)
    DbSet<StockCount> StockCounts { get; }
    DbSet<StockCountLine> StockCountLines { get; }
    DbSet<PlaceMinimumStock> PlaceMinimumStocks { get; }
    // W3 slice 4: later cash discounts on supplier bills (NR-12, NR-17)
    DbSet<SupplierCashDiscount> SupplierCashDiscounts { get; }
    DbSet<SupplierPaymentAllocation> SupplierPaymentAllocations { get; }   // W4 slice 3
    DbSet<BoutiquePOS.Domain.Entities.Finance.Expense> Expenses { get; }   // W4 slice 4
    DbSet<BoutiquePOS.Domain.Entities.Finance.DayBookClose> DayBookCloses { get; }   // W4 slice 4
    DbSet<BoutiquePOS.Domain.Entities.Finance.TenderCheck> TenderChecks { get; }   // W4 slice 5
    DbSet<BoutiquePOS.Domain.Entities.Finance.UpiQrImage> UpiQrImages { get; }   // W5 slice 0
    DbSet<BoutiquePOS.Domain.Entities.Commission.Painter> Painters { get; }   // W5 slice 1
    DbSet<BoutiquePOS.Domain.Entities.Commission.PainterSaleLink> PainterSaleLinks { get; }   // W5 slice 1
    DbSet<BoutiquePOS.Domain.Entities.Commission.CommissionRule> CommissionRules { get; }   // W5 slice 1
    DbSet<BoutiquePOS.Domain.Entities.Commission.CommissionEntry> CommissionEntries { get; }   // W5 slice 1
    DbSet<BoutiquePOS.Domain.Entities.Commission.CommissionPayout> CommissionPayouts { get; }   // W5 slice 1
    DbSet<BoutiquePOS.Domain.Entities.Bulk.BulkJob> BulkJobs { get; }   // W5 slice 4
    DbSet<BoutiquePOS.Domain.Entities.Admin.BackupRecord> BackupRecords { get; }   // W5 slice 6
    DbSet<BoutiquePOS.Domain.Entities.Admin.DeviceProfile> DeviceProfiles { get; }   // W5.1-2a
    // W3 slice 5: supplier documents taken in for review (NR-13, NR-24)
    DbSet<BoutiquePOS.Domain.Entities.Documents.SupplierDocument> SupplierDocuments { get; }
    DbSet<BoutiquePOS.Domain.Entities.Documents.SupplierDocumentFile> SupplierDocumentFiles { get; }
    DbSet<BoutiquePOS.Domain.Entities.Documents.SupplierDocumentEvent> SupplierDocumentEvents { get; }
    DbSet<BoutiquePOS.Domain.Entities.Documents.SupplierDocumentTemplate> SupplierDocumentTemplates { get; }   // W3 slice 6
    DbSet<BoutiquePOS.Domain.Entities.Documents.SupplierItemAlias> SupplierItemAliases { get; }                // W3 slice 6
    DbSet<BoutiquePOS.Domain.Entities.Documents.ExtractionProviderSetting> ExtractionProviderSettings { get; } // W3 slice 9
    DbSet<BoutiquePOS.Domain.Entities.Documents.ExtractionProviderUsage> ExtractionProviderUsages { get; }     // W3 slice 9

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
    DatabaseFacade Database { get; }
    Microsoft.EntityFrameworkCore.Metadata.IModel Model { get; }
}
