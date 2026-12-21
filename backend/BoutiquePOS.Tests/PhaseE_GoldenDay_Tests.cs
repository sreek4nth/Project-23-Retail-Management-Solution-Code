using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Billing.CompleteSale;
using BoutiquePOS.Application.Features.Collections.RecordCollection;
using BoutiquePOS.Application.Features.GoodsReceipts.Create;
using BoutiquePOS.Application.Features.Reconciliation.Daily;
using BoutiquePOS.Application.Features.Reports.Margin;
using BoutiquePOS.Application.Features.Returns.ProcessReturn;
using BoutiquePOS.Application.Features.Returns.SettleRefund;
using BoutiquePOS.Application.Features.Returns.RecordRefund;
using BoutiquePOS.Application.Features.Shifts.Close;
using BoutiquePOS.Application.Features.Shifts.OpenShift;
using BoutiquePOS.Application.Features.SupplierBills;
using BoutiquePOS.Application.Features.SupplierPayments;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Returns;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Identity;
using BoutiquePOS.Infrastructure.Persistence;
using BoutiquePOS.Infrastructure.Services;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BoutiquePOS.Tests;

public class PhaseE_GoldenDay_Tests
{
    // No fallback: a committed default connection string would publish a database
    // password. [PostgreSqlC1Fact] skips these tests unless the variable is set and
    // points at boutiquepos_c1.
    private static string ConnectionString =>
        Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")
        ?? throw new InvalidOperationException("Set ConnectionStrings__DefaultConnection.");

    private class TestTenantContext : ITenantContext
    {
        public Guid TenantId { get; set; }
        public string TenantSlug => "test";
        public bool IsResolved => true;
    }

    private class TestUserContext : ICurrentUserContext
    {
        public Guid UserId { get; set; }
        public Guid TenantId { get; set; }
        public string Email => "test@test";
        public string Role => "BoutiqueOwner";
    }

    private class TestAuditLog : IAuditLogService
    {
        public Task LogAsync(AuditAction action, string entityType, string description,
            Guid? entityId = null, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
        public void LogInTransaction(AuditAction action, string entityType, string description,
            Guid? entityId = null) { }
    }

    private sealed class FakeInvoiceNumberGenerator : IInvoiceNumberGenerator
    {
        private int _counter;
        public Task<string> GenerateNextInvoiceNumberAsync(CancellationToken cancellationToken = default)
            => Task.FromResult("GD-INV-" + Interlocked.Increment(ref _counter).ToString("D4"));
    }

    private static BoutiqueDbContext NewDb(Guid tenantId)
    {
        var opts = new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(ConnectionString).Options;
        return new BoutiqueDbContext(opts, new TestTenantContext { TenantId = tenantId });
    }

    private static IMediator NewMediator(BoutiqueDbContext db, Guid tenantId, Guid userId)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IAppDbContext>(db);
        services.AddSingleton<ITenantContext>(new TestTenantContext { TenantId = tenantId });
        services.AddSingleton<ICurrentUserContext>(new TestUserContext { UserId = userId, TenantId = tenantId });
        services.AddSingleton<IAuditLogService, TestAuditLog>();
        services.AddSingleton<IInvoiceNumberGenerator, FakeInvoiceNumberGenerator>();
        services.AddSingleton<IStoreCreditService>(new StoreCreditService(db));
        services.AddSingleton<IRefundReservationAttemptTracker>(new RefundReservationAttemptTracker(ConnectionString));
        services.AddSingleton<IDailyReconciliationService>(new DailyReconciliationService(db, new TestTenantContext { TenantId = tenantId }));
        services.AddMediatR(cfg =>
        {
            cfg.RegisterServicesFromAssemblyContaining<CompleteSale_Handler>();
            cfg.RegisterServicesFromAssemblyContaining<PostSupplierBill_Handler>();
        });
        return services.BuildServiceProvider().GetRequiredService<IMediator>();
    }

    [PostgreSqlC1Fact]
    public async Task SupplySide_StockBillAndPayment_MatchFixture()
    {
        var tenantId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var mediator = NewMediator(db, tenantId, userId);
        var sfx = Guid.NewGuid().ToString("N")[..6];

        var supplier = new BoutiquePOS.Domain.Entities.Supplier.Supplier { TenantId = tenantId, SupplierCode = "SUP-" + sfx, Name = "GD Supplier", IsActive = true, CreatedByUserId = userId };
        var cat = new Category { TenantId = tenantId, Name = "Cat-" + sfx, IsActive = true };
        var prod = new Product { TenantId = tenantId, Name = "GD Product", ProductCode = "GD-" + sfx, HsnCode = "6109", CategoryId = cat.Id, GstRate = 18m, IsTaxInclusive = false, IsActive = true };
        var variant = new ProductVariant { TenantId = tenantId, ProductId = prod.Id, Sku = "SKU-" + sfx, CostPrice = 60m, SellingPrice = 100m, IsActive = true };
        var po = new PurchaseOrder { TenantId = tenantId, SupplierId = supplier.Id, PoNumber = "PO-" + sfx, OrderDate = DateOnly.FromDateTime(DateTime.UtcNow), Status = PurchaseOrderStatus.Approved, CreatedByUserId = userId };
        var poLine = new PurchaseOrderLineItem { TenantId = tenantId, PurchaseOrderId = po.Id, ProductVariantId = variant.Id, OrderedQuantity = 5m, ExpectedCostPrice = 66m, LineTotal = 330m };
        po.LineItems.Add(poLine);
        db.Suppliers.Add(supplier); db.Categories.Add(cat); db.Products.Add(prod); db.ProductVariants.Add(variant); db.PurchaseOrders.Add(po);
        db.InventoryStocks.Add(new InventoryStock { TenantId = tenantId, ProductVariantId = variant.Id, QuantityOnHand = 10m, AverageCost = 60m, TotalCostValue = 600m });
        await db.SaveChangesAsync();

        var gr = await mediator.Send(new GoodsReceipt_Create_Command { OperationKey = "gr-" + Guid.NewGuid().ToString("N"), PurchaseOrderId = po.Id, ReceivedDate = DateOnly.FromDateTime(DateTime.UtcNow), LineItems = { new GoodsReceipt_LineItem_Dto { PurchaseOrderLineItemId = poLine.Id, ReceivedQuantity = 5, ActualCostPrice = 66m } } });
        Assert.True(gr.IsSuccess, gr.Error);

        var stock = await db.InventoryStocks.IgnoreQueryFilters().FirstAsync(s => s.TenantId == tenantId && s.ProductVariantId == variant.Id);
        Assert.Equal(15m, stock.QuantityOnHand);
        Assert.Equal(62m, stock.AverageCost);
        Assert.Equal(930m, stock.TotalCostValue);
    }

    [PostgreSqlC1Fact]
    public async Task GoldenDay_ConnectedWorkflows_ReconcileToExpectedBalances()
    {
        var tenantId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var mediator = NewMediator(db, tenantId, userId);
        var sfx = Guid.NewGuid().ToString("N")[..6];
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        // Seed an active cashier because shifts and cash movements are attributed to this user.
        var user = new User
        {
            Id = userId,
            TenantId = tenantId,
            Email = $"golden-{sfx}@example.com",
            PasswordHash = "x",
            FullName = "Golden Day Cashier",
            Role = UserRole.Cashier,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();

        // Open the shift with ₹500 float.
        var opened = await mediator.Send(new OpenShift_Command
        {
            StoreId = storeId,
            CashierUserId = userId,
            OpeningFloat = 500m
        });
        Assert.True(opened.IsSuccess, opened.Error);

        // Seed supplier, product, variant, and approved purchase order.
        var supplier = new BoutiquePOS.Domain.Entities.Supplier.Supplier
        {
            TenantId = tenantId,
            SupplierCode = "SUP-" + sfx,
            Name = "Golden Day Supplier",
            IsActive = true,
            CreatedByUserId = userId
        };
        var category = new Category
        {
            TenantId = tenantId,
            Name = "Golden-" + sfx,
            IsActive = true
        };
        var product = new Product
        {
            TenantId = tenantId,
            Name = "Golden Day Product",
            ProductCode = "GD-" + sfx,
            HsnCode = "6109",
            CategoryId = category.Id,
            GstRate = 18m,
            IsTaxInclusive = false,
            IsActive = true
        };
        var variant = new ProductVariant
        {
            TenantId = tenantId,
            ProductId = product.Id,
            Sku = "SKU-" + sfx,
            CostPrice = 60m,
            SellingPrice = 100m,
            IsActive = true
        };
        var po = new PurchaseOrder
        {
            TenantId = tenantId,
            SupplierId = supplier.Id,
            PoNumber = "PO-" + sfx,
            OrderDate = today,
            Status = PurchaseOrderStatus.Approved,
            CreatedByUserId = userId
        };
        var poLine = new PurchaseOrderLineItem
        {
            TenantId = tenantId,
            PurchaseOrderId = po.Id,
            ProductVariantId = variant.Id,
            OrderedQuantity = 5m,
            ExpectedCostPrice = 66m,
            LineTotal = 330m
        };
        po.LineItems.Add(poLine);

        db.Suppliers.Add(supplier);
        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.Add(variant);
        db.PurchaseOrders.Add(po);
        db.InventoryStocks.Add(new InventoryStock
        {
            TenantId = tenantId,
            ProductVariantId = variant.Id,
            QuantityOnHand = 10m,
            AverageCost = 60m,
            TotalCostValue = 600m
        });

        var customer = new Customer
        {
            TenantId = tenantId,
            Name = "Golden Day Customer",
            MobileNumber = "9" + Guid.NewGuid().ToString("N")[..9],
            IsActive = true
        };
        db.Customers.Add(customer);
        // Published fixture: the customer already owes ₹50 from before today
        // (synthetic opening balance; credit sales stay disabled by default).
        db.CustomerLedgers.Add(new CustomerLedger
        {
            TenantId = tenantId,
            CustomerId = customer.Id,
            State = CustomerLedgerState.Posted,
            AmountDelta = 50m,
            BalanceAfter = 50m,
            ReferenceType = "OpeningBalance",
            PostedAt = DateTime.UtcNow.AddDays(-1),
            CreatedByUserId = userId,
            Notes = "Golden Day opening due"
        });
        await db.SaveChangesAsync();

        // Receive 5 units at ₹66. Expected stock: 15 units, average cost ₹62.
        var receipt = await mediator.Send(new GoodsReceipt_Create_Command
        {
            OperationKey = "gr-" + Guid.NewGuid().ToString("N"),
            PurchaseOrderId = po.Id,
            ReceivedDate = today,
            LineItems =
            {
                new GoodsReceipt_LineItem_Dto
                {
                    PurchaseOrderLineItemId = poLine.Id,
                    ReceivedQuantity = 5,
                    ActualCostPrice = 66m
                }
            }
        });
        Assert.True(receipt.IsSuccess, receipt.Error);

        var receiptLine = await db.GoodsReceiptLineItems.IgnoreQueryFilters()
            .SingleAsync(x => x.TenantId == tenantId &&
                              x.GoodsReceiptId == receipt.Data!.GoodsReceiptId);

        var stockAfterReceipt = await db.InventoryStocks.IgnoreQueryFilters()
            .SingleAsync(x => x.TenantId == tenantId &&
                              x.ProductVariantId == variant.Id);
        Assert.Equal(15m, stockAfterReceipt.QuantityOnHand);
        Assert.Equal(62m, stockAfterReceipt.AverageCost);
        Assert.Equal(930m, stockAfterReceipt.TotalCostValue);

        // Post the matched supplier bill and pay ₹100 cash.
        var bill = await mediator.Send(new PostSupplierBill_Command
        {
            SupplierId = supplier.Id,
            PurchaseOrderId = po.Id,
            BillNumber = "BILL-" + sfx,
            BillDate = today,
            Lines =
            {
                new PostSupplierBill_LineInput
                {
                    LineNumber = 1,
                    ProductVariantId = variant.Id,
                    BilledQuantity = 5m,
                    BilledUnitCost = 66m,
                    LineTaxRate = 0m,
                    LineTaxAmount = 0m,
                    MatchedGoodsReceiptLineItemId = receiptLine.Id
                }
            }
        });
        Assert.True(bill.IsSuccess, bill.Error);
        Assert.Equal(330m, bill.Data!.GrandTotal);

        var supplierPayment = await mediator.Send(new RecordSupplierPayment_Command
        {
            SupplierId = supplier.Id,
            PaymentDate = today,
            Amount = 100m,
            PaymentMode = PaymentMode.Cash,
            Reference = "Golden Day supplier payment"
        });
        Assert.True(supplierPayment.IsSuccess, supplierPayment.Error);
        Assert.Equal(230m, supplierPayment.Data!.SupplierBalanceAfter);

        // Sell 3 units: ₹300 taxable + ₹54 GST = ₹354, paid ₹154 cash + ₹200 UPI.
        var sale = await mediator.Send(new CompleteSale_Command
        {
            CustomerId = customer.Id,
            Items =
            {
                new CompleteSaleLineInput
                {
                    ProductVariantId = variant.Id,
                    Quantity = 3m
                }
            },
            Payments =
            {
                new CompleteSalePaymentInput
                {
                    PaymentMode = PaymentMode.Cash,
                    Amount = 154m,
                    CashReceived = 154m,
                    CashApplied = 154m,
                    ChangeGiven = 0m
                },
                new CompleteSalePaymentInput
                {
                    PaymentMode = PaymentMode.UPI,
                    Amount = 200m,
                    ReferenceNumber = "UPI-GD-" + sfx,
                    Operator = "golden-day-test"
                }
            },
            OperationKey = "GD-" + Guid.NewGuid().ToString("N"),
            AcknowledgedGrandTotal = 354m
        });
        Assert.True(sale.IsSuccess, sale.Error);
        Assert.Equal(300m, sale.Data!.TaxableTotal);
        Assert.Equal(54m, sale.Data.GstTotal);
        Assert.Equal(354m, sale.Data.GrandTotal);

        // Simulate a fresh request scope before the return workflow.
        // CompleteSale updates inventory through direct SQL, bypassing EF tracking.
        db.ChangeTracker.Clear();

        var saleItem = await db.Set<SaleItem>().IgnoreQueryFilters()
            .SingleAsync(x => x.TenantId == tenantId && x.SaleId == sale.Data.SaleId);

        // Return one unit: refund is the posted line allocation, ₹100 + ₹18 GST = ₹118 (C4 P0-1).
        var returned = await mediator.Send(new ProcessReturn_Command
        {
            OriginalSaleId = sale.Data.SaleId,
            Items =
            {
                new ReturnItemInput
                {
                    SaleItemId = saleItem.Id,
                    ReturnQuantity = 1m
                }
            },
            ReturnReason = "Golden Day test return",
            Notes = "Integration test"
        });
        Assert.True(returned.IsSuccess, returned.Error);
        Assert.Equal(118m, returned.Data!.TotalRefundableAmount);

        var returnItemId = returned.Data.Items.Single().SaleReturnItemId;
        var reservation = await db.Set<RefundReservation>().IgnoreQueryFilters()
            .SingleAsync(x => x.TenantId == tenantId &&
                              x.SaleReturnItemId == returnItemId);

        var refund = await mediator.Send(new SettleRefund_Command
        {
            RefundReservationId = reservation.Id,
            RefundMode = PaymentMode.Cash
        });
        Assert.True(refund.IsSuccess, refund.Error);
        Assert.Equal(118m, refund.Data!.RefundAmount);

        // Collect ₹30 cash against the ₹50 old due: ₹20 remains outstanding.
        var collection = await mediator.Send(new RecordCollection_Command
        {
            CustomerId = customer.Id,
            Amount = 30m,
            PaymentMode = PaymentMode.Cash,
            IdempotencyKey = Guid.NewGuid(),
            Notes = "Golden Day collection"
        });
        Assert.True(collection.IsSuccess, collection.Error);
        Assert.Equal(30m, collection.Data!.AppliedAmount);
        Assert.Equal(0m, collection.Data.UnappliedAmount);
        Assert.Equal(20m, collection.Data.CurrentExposure);

        // Verify stock after sale and return: 13 units at ₹62 average cost.
        var finalStock = await db.InventoryStocks.IgnoreQueryFilters()
            .SingleAsync(x => x.TenantId == tenantId &&
                              x.ProductVariantId == variant.Id);
        Assert.Equal(13m, finalStock.QuantityOnHand);
        Assert.Equal(62m, finalStock.AverageCost);
        Assert.Equal(806m, finalStock.TotalCostValue);

        // Expected cash: 500 float + 154 cash sale - 118 refund + 30 collection - 100 supplier = ₹466.
        var closed = await mediator.Send(new CloseShift_Command
        {
            ShiftId = opened.Data!.ShiftId,
            CountedCash = 466m
        });
        Assert.True(closed.IsSuccess, closed.Error);
        Assert.Equal(466m, closed.Data!.ExpectedCash);
        Assert.Equal(0m, closed.Data.Variance);

        // Reconciliation sales figures retain original sale totals;
        // returns are reported separately rather than netted into SalesNet.
        var reconciliation = await mediator.Send(new GetDailyReconciliation_Query
        {
            StoreId = storeId,
            BusinessDate = opened.Data.BusinessDate
        });
        Assert.True(reconciliation.IsSuccess, reconciliation.Error);
        Assert.Equal(300m, reconciliation.Data!.SalesNet);
        Assert.Equal(54m, reconciliation.Data.SalesTax);
        Assert.Equal(354m, reconciliation.Data.SalesGross);
        Assert.Equal(100m, reconciliation.Data.ReturnsNet);
        Assert.Equal(18m, reconciliation.Data.ReturnsTax);
        Assert.Equal(118m, reconciliation.Data.ReturnsGross);
        Assert.Equal(200m, reconciliation.Data.NetRevenue);
        Assert.Equal(36m, reconciliation.Data.NetTax);
        Assert.Equal(236m, reconciliation.Data.NetTrade);
        Assert.Equal(154m, reconciliation.Data.CashSales);
        Assert.Equal(118m, reconciliation.Data.RefundCash);
        Assert.Equal(30m, reconciliation.Data.CollectionCash);
        Assert.Equal(100m, reconciliation.Data.SupplierPaymentCash);
        Assert.Equal(466m, reconciliation.Data.ExpectedCash);
        Assert.Equal(466m, reconciliation.Data.CountedCash);
        Assert.Equal(0m, reconciliation.Data.Variance);

        // Published fixture: margin = net revenue 200 - cost of 2 net units sold at 62 = ₹76.
        var margin = await mediator.Send(new GetMarginReport_Query(
            opened.Data.BusinessDate, opened.Data.BusinessDate));
        Assert.True(margin.IsSuccess, margin.Error);
        Assert.Equal(200m, margin.Data!.NetTaxableRevenue);
        Assert.Equal(124m, margin.Data.KnownCostOfGoodsSold);
        Assert.Equal(76m, margin.Data.TotalMargin);

        // Published fixture: customer outstanding ₹20, supplier outstanding ₹230 (asserted above).
        var customerDue = await db.CustomerLedgers.IgnoreQueryFilters()
            .Where(l => l.TenantId == tenantId && l.CustomerId == customer.Id
                     && l.State == CustomerLedgerState.Posted)
            .SumAsync(l => l.AmountDelta);
        Assert.Equal(20m, customerDue);
    }
}