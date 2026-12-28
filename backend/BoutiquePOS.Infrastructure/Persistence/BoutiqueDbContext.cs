using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Audit;
using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Integrations;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Printing;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Entities.Tax;
using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Entities.Settings;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Persistence.Configurations.Integrations;
using BoutiquePOS.Infrastructure.Persistence.Configurations.Inventory;
using BoutiquePOS.Infrastructure.Persistence.Configurations.Purchasing;
using BoutiquePOS.Infrastructure.Persistence.Configurations.Supplier;
using BoutiquePOS.Infrastructure.Persistence.Configurations.Shifts;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Infrastructure.Persistence;

public class BoutiqueDbContext : DbContext, IAppDbContext
{
    private readonly ITenantContext? _tenantContext;

    public Guid CurrentTenantId => _tenantContext is { IsResolved: true } t ? t.TenantId : Guid.Empty;
    public bool IsTenantResolved => _tenantContext is { IsResolved: true };

    public BoutiqueDbContext(DbContextOptions<BoutiqueDbContext> options, ITenantContext? tenantContext = null)
        : base(options)
    {
        _tenantContext = tenantContext;
    }

    // Phase 0 - Foundation
    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<User> Users => Set<User>();

    // Phase 1 - Product Master
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Brand> Brands => Set<Brand>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductVariant> ProductVariants => Set<ProductVariant>();

    // Phase 2 - Inventory
    public DbSet<InventoryStock> InventoryStocks => Set<InventoryStock>();
    public DbSet<StockEntry> StockEntries => Set<StockEntry>();
    public DbSet<StockAdjustment> StockAdjustments => Set<StockAdjustment>();
    public DbSet<InventoryLedger> InventoryLedger => Set<InventoryLedger>();
    public DbSet<StockCostLayer> StockCostLayers => Set<StockCostLayer>();
    public DbSet<LowStockConfiguration> LowStockConfigurations => Set<LowStockConfiguration>();

    // Phase 3 - Billing
    public DbSet<BoutiquePOS.Domain.Entities.Billing.InvoiceSeries> InvoiceSeries => Set<BoutiquePOS.Domain.Entities.Billing.InvoiceSeries>();
    public DbSet<BoutiquePOS.Domain.Entities.Billing.PostedOperation> PostedOperations => Set<BoutiquePOS.Domain.Entities.Billing.PostedOperation>();
    public DbSet<BoutiquePOS.Domain.Entities.Billing.Sale> Sales => Set<BoutiquePOS.Domain.Entities.Billing.Sale>();
    public DbSet<BoutiquePOS.Domain.Entities.Billing.SaleItem> SaleItems => Set<BoutiquePOS.Domain.Entities.Billing.SaleItem>();
    public DbSet<BoutiquePOS.Domain.Entities.Billing.SaleVoid> SaleVoids => Set<BoutiquePOS.Domain.Entities.Billing.SaleVoid>();
    public DbSet<BoutiquePOS.Domain.Entities.Billing.Payment> Payments => Set<BoutiquePOS.Domain.Entities.Billing.Payment>();
    public DbSet<BoutiquePOS.Domain.Entities.Billing.PaymentSplit> PaymentSplits => Set<BoutiquePOS.Domain.Entities.Billing.PaymentSplit>();

    // C3 DEC-06: manager approval tokens
    public DbSet<BoutiquePOS.Domain.Entities.Billing.ApprovalToken> ApprovalTokens => Set<BoutiquePOS.Domain.Entities.Billing.ApprovalToken>();
    public DbSet<BoutiquePOS.Domain.Entities.Billing.Invoice> Invoices => Set<BoutiquePOS.Domain.Entities.Billing.Invoice>();
    public DbSet<BoutiquePOS.Domain.Entities.Billing.SalesInventoryMovement> SalesInventoryMovements => Set<BoutiquePOS.Domain.Entities.Billing.SalesInventoryMovement>();
    
    // C3: barcode aliases
    public DbSet<BoutiquePOS.Domain.Entities.Catalog.ProductVariantBarcode> ProductVariantBarcodes => Set<BoutiquePOS.Domain.Entities.Catalog.ProductVariantBarcode>();

    // C2: Durable Drafts
    public DbSet<BoutiquePOS.Domain.Entities.Billing.SaleDraft> SaleDrafts => Set<BoutiquePOS.Domain.Entities.Billing.SaleDraft>();

    // Phase 4 - Customers
    public DbSet<BoutiquePOS.Domain.Entities.Customer.Customer> Customers => Set<BoutiquePOS.Domain.Entities.Customer.Customer>();

    // Phase 5 - Returns
    public DbSet<BoutiquePOS.Domain.Entities.Returns.SaleReturn> SaleReturns => Set<BoutiquePOS.Domain.Entities.Returns.SaleReturn>();
    public DbSet<BoutiquePOS.Domain.Entities.Returns.SaleReturnItem> SaleReturnItems => Set<BoutiquePOS.Domain.Entities.Returns.SaleReturnItem>();
    public DbSet<BoutiquePOS.Domain.Entities.Returns.ExchangeTransaction> ExchangeTransactions => Set<BoutiquePOS.Domain.Entities.Returns.ExchangeTransaction>();
    public DbSet<BoutiquePOS.Domain.Entities.Returns.RefundTransaction> RefundTransactions => Set<BoutiquePOS.Domain.Entities.Returns.RefundTransaction>();
    public DbSet<BoutiquePOS.Domain.Entities.Returns.ReturnLedger> ReturnLedger => Set<BoutiquePOS.Domain.Entities.Returns.ReturnLedger>();
    public DbSet<BoutiquePOS.Domain.Entities.Returns.RefundReservation> RefundReservations => Set<BoutiquePOS.Domain.Entities.Returns.RefundReservation>();

    // Phase 7 - GST, Printing, Audit
    public DbSet<GstConfiguration> GstConfigurations => Set<GstConfiguration>();
    public DbSet<HsnCode> HsnCodes => Set<HsnCode>();
    public DbSet<ProductTaxMapping> ProductTaxMappings => Set<ProductTaxMapping>();
    public DbSet<InvoicePrintLog> InvoicePrintLogs => Set<InvoicePrintLog>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    // Phase 8 - Suppliers
    public DbSet<BoutiquePOS.Domain.Entities.Supplier.Supplier> Suppliers => Set<BoutiquePOS.Domain.Entities.Supplier.Supplier>();
    public DbSet<BoutiquePOS.Domain.Entities.Supplier.SupplierContact> SupplierContacts => Set<BoutiquePOS.Domain.Entities.Supplier.SupplierContact>();

    // Phase 9 - Purchase Orders
    public DbSet<PurchaseOrder> PurchaseOrders => Set<PurchaseOrder>();
    public DbSet<PurchaseOrderLineItem> PurchaseOrderLineItems => Set<PurchaseOrderLineItem>();
    public DbSet<GoodsReceipt> GoodsReceipts => Set<GoodsReceipt>();
    public DbSet<GoodsReceiptLineItem> GoodsReceiptLineItems => Set<GoodsReceiptLineItem>();

    public DbSet<SupplierBill> SupplierBills => Set<SupplierBill>();
    public DbSet<SupplierBillLineItem> SupplierBillLineItems => Set<SupplierBillLineItem>();
    public DbSet<SupplierPayment> SupplierPayments => Set<SupplierPayment>();
    public DbSet<PurchaseReturn> PurchaseReturns => Set<PurchaseReturn>();
    public DbSet<PurchaseReturnLineItem> PurchaseReturnLineItems => Set<PurchaseReturnLineItem>();
    public DbSet<SupplierLedger> SupplierLedgers => Set<SupplierLedger>();

    // Phase 10 - Commerce Integrations
    public DbSet<IntegrationProvider> IntegrationProviders => Set<IntegrationProvider>();
    public DbSet<IntegrationCredential> IntegrationCredentials => Set<IntegrationCredential>();
    public DbSet<IntegrationMapping> IntegrationMappings => Set<IntegrationMapping>();
    public DbSet<ExternalProductMapping> ExternalProductMappings => Set<ExternalProductMapping>();
    public DbSet<ExternalOrder> ExternalOrders => Set<ExternalOrder>();
    public DbSet<ExternalOrderItem> ExternalOrderItems => Set<ExternalOrderItem>();
    public DbSet<IntegrationSyncLog> IntegrationSyncLogs => Set<IntegrationSyncLog>();
    public DbSet<IntegrationErrorLog> IntegrationErrorLogs => Set<IntegrationErrorLog>();
    public DbSet<NotificationQueue> NotificationQueue => Set<NotificationQueue>();

    // C4 Phase D - customer credit, store credit, collections
    public DbSet<CustomerLedger> CustomerLedgers => Set<CustomerLedger>();
    public DbSet<StoreCreditLedger> StoreCreditLedgers => Set<StoreCreditLedger>();
    public DbSet<StoreCreditAccount> StoreCreditAccounts => Set<StoreCreditAccount>();
    public DbSet<CreditLimitApproval> CreditLimitApprovals => Set<CreditLimitApproval>();
    public DbSet<CustomerCollection> CustomerCollections => Set<CustomerCollection>();
    public DbSet<CustomerCollectionAllocation> CustomerCollectionAllocations => Set<CustomerCollectionAllocation>();

    // C4 Phase E - shifts, cash close, business day, variance, reopen
    public DbSet<ShopConfiguration> ShopConfigurations => Set<ShopConfiguration>();
    public DbSet<Shift> Shifts => Set<Shift>();
    public DbSet<CashMovement> CashMovements => Set<CashMovement>();
    public DbSet<ShiftClose> ShiftCloses => Set<ShiftClose>();
    
    // W1 NR-01 - organisation scope
    public DbSet<LegalEntity> LegalEntities => Set<LegalEntity>();
    public DbSet<Shop> Shops => Set<Shop>();
    public DbSet<Godown> Godowns => Set<Godown>();
    public DbSet<Counter> Counters => Set<Counter>();
    public DbSet<UserShopGrant> UserShopGrants => Set<UserShopGrant>();
    
    // W1 NR-22 - versioned configuration
    public DbSet<ConfigurationValue> ConfigurationValues => Set<ConfigurationValue>();

    // W1 NR-05 - units
    public DbSet<UnitOfMeasure> UnitsOfMeasure => Set<UnitOfMeasure>();
    public DbSet<ProductVariantUnit> ProductVariantUnits => Set<ProductVariantUnit>();

    // W1 NR-06/NR-07 - rates
    public DbSet<VariantRate> VariantRates => Set<VariantRate>();
    public DbSet<VariantRateChange> VariantRateChanges => Set<VariantRateChange>();

    // W1 ADM-20/OPS-21 - support access
    public DbSet<SupportAccessGrant> SupportAccessGrants => Set<SupportAccessGrant>();

    // W2 NR-08/NR-09 - estimates
    public DbSet<BoutiquePOS.Domain.Entities.Estimates.Estimate> Estimates => Set<BoutiquePOS.Domain.Entities.Estimates.Estimate>();
    public DbSet<BoutiquePOS.Domain.Entities.Estimates.EstimateLine> EstimateLines => Set<BoutiquePOS.Domain.Entities.Estimates.EstimateLine>();
    // W2 slice 7: operation status (check W2-08)
    public DbSet<BoutiquePOS.Domain.Entities.Operations.OperationAttempt> OperationAttempts => Set<BoutiquePOS.Domain.Entities.Operations.OperationAttempt>();
    // W2 slice 8a/8b: stock by place and stock transfers (NR-14)
    public DbSet<LocationStock> LocationStocks => Set<LocationStock>();
    public DbSet<LocationStockMovement> LocationStockMovements => Set<LocationStockMovement>();
    public DbSet<DeliveryTask> DeliveryTasks => Set<DeliveryTask>();               // W4 slice 6
    public DbSet<DeliveryTaskLine> DeliveryTaskLines => Set<DeliveryTaskLine>();   // W4 slice 6
    public DbSet<DeliveryTaskEvent> DeliveryTaskEvents => Set<DeliveryTaskEvent>(); // W4 slice 6
    public DbSet<StockTransfer> StockTransfers => Set<StockTransfer>();
    public DbSet<StockTransferLine> StockTransferLines => Set<StockTransferLine>();
    // W2 slice 8c: stock counts and minimum stock per place (NR-14, NR-15)
    public DbSet<StockCount> StockCounts => Set<StockCount>();
    public DbSet<StockCountLine> StockCountLines => Set<StockCountLine>();
    public DbSet<PlaceMinimumStock> PlaceMinimumStocks => Set<PlaceMinimumStock>();
    // W3 slice 4: later cash discounts on supplier bills (NR-12, NR-17)
    public DbSet<SupplierCashDiscount> SupplierCashDiscounts => Set<SupplierCashDiscount>();
    public DbSet<SupplierPaymentAllocation> SupplierPaymentAllocations => Set<SupplierPaymentAllocation>();   // W4 slice 3
    public DbSet<BoutiquePOS.Domain.Entities.Finance.Expense> Expenses => Set<BoutiquePOS.Domain.Entities.Finance.Expense>();   // W4 slice 4
    public DbSet<BoutiquePOS.Domain.Entities.Finance.DayBookClose> DayBookCloses => Set<BoutiquePOS.Domain.Entities.Finance.DayBookClose>();   // W4 slice 4
    public DbSet<BoutiquePOS.Domain.Entities.Finance.TenderCheck> TenderChecks => Set<BoutiquePOS.Domain.Entities.Finance.TenderCheck>();   // W4 slice 5
    public DbSet<BoutiquePOS.Domain.Entities.Finance.UpiQrImage> UpiQrImages => Set<BoutiquePOS.Domain.Entities.Finance.UpiQrImage>();   // W5 slice 0
    public DbSet<BoutiquePOS.Domain.Entities.Commission.Painter> Painters => Set<BoutiquePOS.Domain.Entities.Commission.Painter>();   // W5 slice 1
    public DbSet<BoutiquePOS.Domain.Entities.Commission.PainterSaleLink> PainterSaleLinks => Set<BoutiquePOS.Domain.Entities.Commission.PainterSaleLink>();   // W5 slice 1
    public DbSet<BoutiquePOS.Domain.Entities.Commission.CommissionRule> CommissionRules => Set<BoutiquePOS.Domain.Entities.Commission.CommissionRule>();   // W5 slice 1
    public DbSet<BoutiquePOS.Domain.Entities.Commission.CommissionEntry> CommissionEntries => Set<BoutiquePOS.Domain.Entities.Commission.CommissionEntry>();   // W5 slice 1
    public DbSet<BoutiquePOS.Domain.Entities.Commission.CommissionPayout> CommissionPayouts => Set<BoutiquePOS.Domain.Entities.Commission.CommissionPayout>();   // W5 slice 1
    public DbSet<BoutiquePOS.Domain.Entities.Bulk.BulkJob> BulkJobs => Set<BoutiquePOS.Domain.Entities.Bulk.BulkJob>();   // W5 slice 4
    public DbSet<BoutiquePOS.Domain.Entities.Admin.BackupRecord> BackupRecords => Set<BoutiquePOS.Domain.Entities.Admin.BackupRecord>();   // W5 slice 6
    public DbSet<BoutiquePOS.Domain.Entities.Admin.DeviceProfile> DeviceProfiles => Set<BoutiquePOS.Domain.Entities.Admin.DeviceProfile>();   // W5.1-2a
    // W3 slice 5: supplier documents taken in for review (NR-13, NR-24)
    public DbSet<BoutiquePOS.Domain.Entities.Documents.SupplierDocument> SupplierDocuments => Set<BoutiquePOS.Domain.Entities.Documents.SupplierDocument>();
    public DbSet<BoutiquePOS.Domain.Entities.Documents.SupplierDocumentFile> SupplierDocumentFiles => Set<BoutiquePOS.Domain.Entities.Documents.SupplierDocumentFile>();
    public DbSet<BoutiquePOS.Domain.Entities.Documents.SupplierDocumentEvent> SupplierDocumentEvents => Set<BoutiquePOS.Domain.Entities.Documents.SupplierDocumentEvent>();
    public DbSet<BoutiquePOS.Domain.Entities.Documents.SupplierDocumentTemplate> SupplierDocumentTemplates => Set<BoutiquePOS.Domain.Entities.Documents.SupplierDocumentTemplate>();   // W3 slice 6
    public DbSet<BoutiquePOS.Domain.Entities.Documents.SupplierItemAlias> SupplierItemAliases => Set<BoutiquePOS.Domain.Entities.Documents.SupplierItemAlias>();                     // W3 slice 6
    public DbSet<BoutiquePOS.Domain.Entities.Documents.ExtractionProviderSetting> ExtractionProviderSettings => Set<BoutiquePOS.Domain.Entities.Documents.ExtractionProviderSetting>(); // W3 slice 9
    public DbSet<BoutiquePOS.Domain.Entities.Documents.ExtractionProviderUsage> ExtractionProviderUsages => Set<BoutiquePOS.Domain.Entities.Documents.ExtractionProviderUsage>();       // W3 slice 9

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Phase 0: Tenant
        modelBuilder.Entity<Tenant>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Name).IsRequired().HasMaxLength(200);
            entity.Property(e => e.Slug).IsRequired().HasMaxLength(100);
            entity.HasIndex(e => e.Slug).IsUnique();
        });

        // Phase 0: User
        modelBuilder.Entity<User>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Email).IsRequired().HasMaxLength(200);
            entity.Property(e => e.PasswordHash).IsRequired();
            entity.Property(e => e.PinHash).HasMaxLength(200);
            entity.Property(e => e.FullName).IsRequired().HasMaxLength(200);
            entity.Property(e => e.Role).HasMaxLength(50);
            entity.HasIndex(e => new { e.TenantId, e.Email }).IsUnique();
        });

        // Phase 1: Category
        modelBuilder.Entity<Category>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Name).IsRequired().HasMaxLength(200);
            entity.Property(e => e.Description).HasMaxLength(500);
            entity.HasIndex(e => new { e.TenantId, e.Name }).IsUnique();
        });

        // Phase 1: Brand
        modelBuilder.Entity<Brand>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Name).IsRequired().HasMaxLength(200);
            entity.Property(e => e.Description).HasMaxLength(500);
            entity.HasIndex(e => new { e.TenantId, e.Name }).IsUnique();
        });

        // Phase 1: Product
        modelBuilder.Entity<Product>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Name).IsRequired().HasMaxLength(300);
            entity.Property(e => e.ProductCode).IsRequired().HasMaxLength(100);
            entity.Property(e => e.Description).HasMaxLength(1000);
            entity.Property(e => e.GstRate).HasColumnType("numeric(5,2)");
            entity.HasIndex(e => new { e.TenantId, e.ProductCode }).IsUnique();
            entity.HasOne(e => e.Category)
                  .WithMany()
                  .HasForeignKey(e => e.CategoryId)
                  .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.Brand)
                  .WithMany()
                  .HasForeignKey(e => e.BrandId)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        // Phase 1: ProductVariant
        modelBuilder.Entity<ProductVariant>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Sku).IsRequired().HasMaxLength(150);
            entity.Property(e => e.Size).HasMaxLength(50);
            entity.Property(e => e.Color).HasMaxLength(50);
            entity.Property(e => e.CostPrice).HasColumnType("numeric(18,2)");
            entity.Property(e => e.SellingPrice).HasColumnType("numeric(18,2)");
            entity.HasIndex(e => new { e.TenantId, e.Sku }).IsUnique();
            entity.HasOne(e => e.Product)
                  .WithMany(p => p.Variants)
                  .HasForeignKey(e => e.ProductId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        // C3: barcode aliases (scoped uniqueness per tenant)
        modelBuilder.Entity<BoutiquePOS.Domain.Entities.Catalog.ProductVariantBarcode>(entity =>
        {
            entity.ToTable("product_variant_barcodes");
            entity.Property(e => e.Barcode).IsRequired().HasMaxLength(100);
            entity.Property(e => e.Note).HasMaxLength(200);
            entity.HasIndex(e => new { e.TenantId, e.Barcode }).IsUnique();
            entity.HasOne(e => e.ProductVariant)
                  .WithMany(v => v.Barcodes)
                  .HasForeignKey(e => e.ProductVariantId)
                  .OnDelete(DeleteBehavior.Cascade);
            // W7-4 (GAP-W7-003): optional sell unit of the barcode (null = base unit).
            entity.HasOne(e => e.UnitOfMeasure)
                  .WithMany()
                  .HasForeignKey(e => e.UnitOfMeasureId)
                  .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => e.UnitOfMeasureId).HasDatabaseName("ix_product_variant_barcodes_unit");
        });

        // Phase 2: Inventory
        modelBuilder.ApplyConfiguration(new InventoryStockConfiguration());
        modelBuilder.ApplyConfiguration(new StockEntryConfiguration());
        modelBuilder.ApplyConfiguration(new StockAdjustmentConfiguration());
        modelBuilder.ApplyConfiguration(new InventoryLedgerConfiguration());
        modelBuilder.ApplyConfiguration(new StockCostLayerConfiguration());
        modelBuilder.ApplyConfiguration(new LowStockConfigurationConfiguration());

        // Phase 3: Billing
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Billing.InvoiceSeriesConfiguration());
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Billing.PostedOperationConfiguration());
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Billing.SaleConfiguration());
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Billing.SaleItemConfiguration());
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Billing.PaymentConfiguration());
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Billing.PaymentSplitConfiguration());
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Billing.ApprovalTokenConfiguration());
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Billing.InvoiceConfiguration());
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Billing.SalesInventoryMovementConfiguration());
        // C4 P0-5: posted-sale void record.
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Billing.SaleVoidConfiguration());

        // Phase 7: Audit (C4 Option 2 ? AuditLog only)
        // Note: the other four Phase 7 config classes (GstConfiguration, HsnCode,
        // ProductTaxMapping, InvoicePrintLog) remain unwired; tracked as C4-D15.
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Audit.AuditLogConfiguration());

    // C2: Durable Drafts
        modelBuilder.Entity<BoutiquePOS.Domain.Entities.Billing.SaleDraft>(entity =>
        {
            entity.ToTable("sale_drafts");
            entity.Property(e => e.DraftPayloadJson).HasColumnType("jsonb");
        });

        // Phase 4: Customers
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Customer.CustomerConfiguration());

        // Phase 5: Returns
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Returns.SaleReturnConfiguration());
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Returns.SaleReturnItemConfiguration());
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Returns.ExchangeTransactionConfiguration());
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Returns.RefundTransactionConfiguration());
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Returns.ReturnLedgerConfiguration());
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Returns.RefundReservationConfiguration());

        // Phase 8: Suppliers
        modelBuilder.ApplyConfiguration(new SupplierConfiguration());
        modelBuilder.ApplyConfiguration(new SupplierContactConfiguration());

        // Phase 9: Purchase Orders
        modelBuilder.ApplyConfiguration(new PurchaseOrderConfiguration());
        modelBuilder.ApplyConfiguration(new PurchaseOrderLineItemConfiguration());
        modelBuilder.ApplyConfiguration(new GoodsReceiptConfiguration());
        modelBuilder.ApplyConfiguration(new GoodsReceiptLineItemConfiguration());
        modelBuilder.ApplyConfiguration(new SupplierBillConfiguration());
        modelBuilder.ApplyConfiguration(new SupplierBillLineItemConfiguration());
        modelBuilder.ApplyConfiguration(new SupplierPaymentConfiguration());
        modelBuilder.ApplyConfiguration(new PurchaseReturnConfiguration());
        modelBuilder.ApplyConfiguration(new PurchaseReturnLineItemConfiguration());
        modelBuilder.ApplyConfiguration(new SupplierLedgerConfiguration());
        modelBuilder.ApplyConfiguration(new SupplierCashDiscountConfiguration());   // W3 slice 4
        modelBuilder.ApplyConfiguration(new SupplierPaymentAllocationConfiguration());   // W4 slice 3
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Finance.ExpenseConfiguration());        // W4 slice 4
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Finance.DayBookCloseConfiguration());   // W4 slice 4
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Finance.TenderCheckConfiguration());    // W4 slice 5
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Finance.UpiQrImageConfiguration());     // W5 slice 0
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Commission.PainterConfiguration());   // W5 slice 1
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Commission.PainterSaleLinkConfiguration());   // W5 slice 1
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Commission.CommissionRuleConfiguration());   // W5 slice 1
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Commission.CommissionEntryConfiguration());   // W5 slice 1
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Commission.CommissionPayoutConfiguration());   // W5 slice 1
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Bulk.BulkJobConfiguration());   // W5 slice 4
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Admin.BackupRecordConfiguration());   // W5 slice 6
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Admin.DeviceProfileConfiguration());   // W5.1-2a
        // W3 slice 5: supplier documents
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Documents.SupplierDocumentConfiguration());
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Documents.SupplierDocumentFileConfiguration());
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Documents.SupplierDocumentEventConfiguration());
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Documents.SupplierDocumentTemplateConfiguration());
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Documents.SupplierItemAliasConfiguration());
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Documents.ExtractionProviderSettingConfiguration());
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Documents.ExtractionProviderUsageConfiguration());

        // C4 Phase D: Customer credit, store credit, collections
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Customer.CustomerLedgerConfiguration());
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Customer.StoreCreditLedgerConfiguration());
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Customer.StoreCreditAccountConfiguration());
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Customer.CreditLimitApprovalConfiguration());
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Customer.CustomerCollectionConfiguration());
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Customer.CustomerCollectionAllocationConfiguration());

        // Phase 10: Commerce Integrations
        modelBuilder.ApplyConfiguration(new IntegrationProviderConfiguration());
        modelBuilder.ApplyConfiguration(new IntegrationCredentialConfiguration());
        modelBuilder.ApplyConfiguration(new IntegrationMappingConfiguration());
        modelBuilder.ApplyConfiguration(new ExternalProductMappingConfiguration());
        modelBuilder.ApplyConfiguration(new ExternalOrderConfiguration());
        modelBuilder.ApplyConfiguration(new ExternalOrderItemConfiguration());
        modelBuilder.ApplyConfiguration(new IntegrationSyncLogConfiguration());
        modelBuilder.ApplyConfiguration(new IntegrationErrorLogConfiguration());
        modelBuilder.ApplyConfiguration(new NotificationQueueConfiguration());

        // C4 Phase E - shifts, cash close, business day, variance, reopen
        modelBuilder.ApplyConfiguration(new ShopConfigurationConfiguration());
        modelBuilder.ApplyConfiguration(new ShiftConfiguration());
        modelBuilder.ApplyConfiguration(new CashMovementConfiguration());
        modelBuilder.ApplyConfiguration(new ShiftCloseConfiguration());
        
        // W1 NR-01 - organisation scope
        modelBuilder.ApplyConfiguration(new Configurations.Organization.LegalEntityTableConfiguration());
        modelBuilder.ApplyConfiguration(new Configurations.Organization.ShopTableConfiguration());
        modelBuilder.ApplyConfiguration(new Configurations.Organization.GodownTableConfiguration());
        modelBuilder.ApplyConfiguration(new Configurations.Organization.CounterTableConfiguration());
        modelBuilder.ApplyConfiguration(new Configurations.Organization.UserShopGrantTableConfiguration());
        modelBuilder.ApplyConfiguration(new Configurations.Settings.ConfigurationValueTableConfiguration());
        modelBuilder.ApplyConfiguration(new Configurations.Catalog.UnitOfMeasureTableConfiguration());
        modelBuilder.ApplyConfiguration(new Configurations.Catalog.ProductVariantUnitTableConfiguration());
        modelBuilder.ApplyConfiguration(new Configurations.Catalog.VariantRateTableConfiguration());
        modelBuilder.ApplyConfiguration(new Configurations.Catalog.VariantRateChangeTableConfiguration());
        // W2 slice 6a - estimates
        modelBuilder.ApplyConfiguration(new Configurations.Estimates.EstimateConfiguration());
        modelBuilder.ApplyConfiguration(new Configurations.Estimates.EstimateLineConfiguration());
        modelBuilder.ApplyConfiguration(new Configurations.Operations.OperationAttemptConfiguration());
        modelBuilder.ApplyConfiguration(new LocationStockConfiguration());
        modelBuilder.ApplyConfiguration(new LocationStockMovementConfiguration());
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Inventory.DeliveryTaskConfiguration());       // W4 slice 6
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Inventory.DeliveryTaskLineConfiguration());   // W4 slice 6
        modelBuilder.ApplyConfiguration(new BoutiquePOS.Infrastructure.Persistence.Configurations.Inventory.DeliveryTaskEventConfiguration());  // W4 slice 6
        modelBuilder.ApplyConfiguration(new StockTransferConfiguration());
        modelBuilder.ApplyConfiguration(new StockTransferLineConfiguration());
        modelBuilder.ApplyConfiguration(new StockCountConfiguration());
        modelBuilder.ApplyConfiguration(new StockCountLineConfiguration());
        modelBuilder.ApplyConfiguration(new PlaceMinimumStockConfiguration());
        modelBuilder.ApplyConfiguration(new Configurations.Organization.SupportAccessGrantConfiguration());

        // C1 Final Fix: Enforce numeric(18,3) for all decimal quantity properties across the schema
        foreach (var property in modelBuilder.Model.GetEntityTypes()
                     .SelectMany(t => t.GetProperties())
                     .Where(p => p.ClrType == typeof(decimal) || p.ClrType == typeof(decimal?)))
        {
            if (property.Name == "Quantity" || 
                property.Name == "QuantityOnHand" || 
                property.Name == "QuantityBefore" || 
                property.Name == "QuantityAfter" || 
                property.Name == "QuantityChange" || 
                property.Name == "QuantityDeducted" ||
                property.Name == "ReturnQuantity" ||
                property.Name == "OrderedQuantity" ||
                property.Name == "ReceivedQuantity" ||
                property.Name == "ReplacementQuantity")
            {
                property.SetPrecision(18);
                property.SetScale(3);
            }
        }

        // C1 DEF-01: Apply tenant query filter to every TenantAwareEntity (fail-closed).
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (typeof(TenantAwareEntity).IsAssignableFrom(entityType.ClrType))
            {
                var method = typeof(BoutiqueDbContext)
                    .GetMethod(nameof(ApplyTenantFilter),
                        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
                method.MakeGenericMethod(entityType.ClrType).Invoke(this, new object[] { modelBuilder });
            }
        }
    }

    private void ApplyTenantFilter<TEntity>(ModelBuilder modelBuilder) where TEntity : TenantAwareEntity
    {
        modelBuilder.Entity<TEntity>().HasQueryFilter(
            e => IsTenantResolved && e.TenantId == CurrentTenantId);
    }

    public override int SaveChanges()
    {
        AutoAssignTenantId();
        return base.SaveChanges();
    }

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        AutoAssignTenantId();

        // W4 slice 1 (NR-16, NR-17): customer and supplier money records belong to a shop's books and its
        // legal entity (filled from the record they come from when the handler did not set them).
        if (Database.IsRelational())
            await BoutiquePOS.Application.Common.Finance.FinanceBooks.AssignAsync(this, cancellationToken);

        // W2 slice 8a (NR-14): every sellable stock change (an added inventory ledger row) is also
        // placed at a shop or godown, in the same transaction (see StockPlacementService).
        var ledgers = Database.IsRelational()
            ? ChangeTracker.Entries<InventoryLedger>()
                .Where(e => e.State == EntityState.Added && e.Entity.QuantityChange != 0m)
                .Select(e => e.Entity).ToList()
            : new List<InventoryLedger>();
        if (ledgers.Count == 0)
            return await base.SaveChangesAsync(cancellationToken);

        var own = Database.CurrentTransaction is null ? await Database.BeginTransactionAsync(cancellationToken) : null;
        try
        {
            var saved = await base.SaveChangesAsync(cancellationToken);
            if (await BoutiquePOS.Application.Common.Inventory.StockPlacementService.PlaceLedgerAsync(this, ledgers, cancellationToken))
                await base.SaveChangesAsync(cancellationToken);
            if (own is not null)
                await own.CommitAsync(cancellationToken);
            return saved;
        }
        finally
        {
            if (own is not null)
                await own.DisposeAsync();
        }
    }

    private void AutoAssignTenantId()
    {
        if (!IsTenantResolved) return;
        foreach (var entry in ChangeTracker.Entries<TenantAwareEntity>())
        {
            if (entry.State == EntityState.Added && entry.Entity.TenantId == Guid.Empty)
            {
                entry.Entity.TenantId = CurrentTenantId;
            }
        }
    }
}
