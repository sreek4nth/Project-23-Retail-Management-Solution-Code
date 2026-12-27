using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Common.Billing;

/// <summary>
/// C4 ADR 007 Step 1 - the posting core extracted from CompleteSale_Handler, with NO
/// behaviour change (existing CompleteSale tests must stay green against this).
/// Covers: Sale/SaleItem/Payment/PaymentSplit/Invoice creation, the credit-sale ledger
/// entry, store-credit redemption, stock decrement + inventory ledger + sales-inventory-
/// movement rows, and the two posting-time audit log entries (InvoiceGenerated,
/// SalePriceOverridden).
///
/// All validation (stock availability, discount threshold, manager approval token,
/// credit limit check, idempotency/replay) stays in the caller - this is posting only,
/// so ProcessExchange's replacement-sale leg (ADR 007) can call it too once that
/// validation has been done for the exchange context.
/// </summary>
public static class SalePostingService
{
    public sealed record LineInput(
        Guid ProductVariantId,
        decimal Quantity,
        DiscountType? LineDiscountType,
        decimal? LineDiscountValue,
        decimal? OverrideUnitPrice,
        // W1 slice 7c: list price of the line (a selling rate's price), the rate slot and its name.
        // Trailing optional params: null = catalogue SellingPrice, so other callers are unaffected.
        decimal? ListUnitPrice = null,
        int? RateSlot = null,
        string? RateName = null,
        // W2 slice 4a: the unit the line was typed in (null = base unit).
        BoutiquePOS.Application.Features.Units.LineUnitSnapshot? Unit = null);

    public sealed record PaymentInput(
        PaymentMode PaymentMode,
        decimal Amount,
        string? ReferenceNumber,
        decimal? CashReceived,
        decimal? CashApplied,
        decimal? ChangeGiven,
        string? Operator,
        // C4 ADR 007 Step 3b: set only for the ExchangeCredit split on a
        // replacement sale, linking the PaymentSplit back to the SaleReturn
        // whose value funded it. Trailing optional param so existing
        // positional call sites (CompleteSale_Handler) are unaffected.
        Guid? ExchangeSaleReturnId = null);

    public sealed record Input(
        Guid TenantId,
        Guid CashierUserId,
        Guid? ShiftId,
        Guid? CustomerId,
        string? CustomerReference,
        Domain.Entities.Customer.Customer? Customer,
        Dictionary<Guid, ProductVariant> VariantMap,
        IReadOnlyList<LineInput> Items,
        IReadOnlyList<PaymentInput> Payments,
        DiscountType? InvoiceDiscountType,
        decimal? InvoiceDiscountValue,
        SaleCalculator.SaleCalculationResult Calc,
        bool IsCreditSale,
        decimal CreditPortion,
        Guid? CreditApprovalTokenId,
        ApprovalToken? ApprovalToken,
        // W2 slice 2a (GAP-W1-021): from the posting shift (ShiftGuard.ResolveScopeForPostingAsync).
        Guid? ShopId = null,
        Guid? CounterId = null);

    public sealed record Output(
        Sale Sale,
        List<SaleItem> SaleItems,
        Invoice Invoice,
        string InvoiceNumber);

    private static readonly TimeZoneInfo IstZone =
        TimeZoneInfo.FindSystemTimeZoneById("India Standard Time");

    public static async Task<Result<Output>> PostAsync(
        IAppDbContext context,
        IInvoiceNumberGenerator invoiceNumberGenerator,
        IAuditLogService auditLog,
        IStoreCreditService storeCredit,
        Input input,
        CancellationToken cancellationToken)
    {
        var tenantId = input.TenantId;
        var calc = input.Calc;

        // W6 F-84: seller name and GSTIN of the shop's legal entity; refused before anything is posted
        // when a non-main entity has no GSTIN.
        var (identity, identityError, identityCode) = await InvoiceIdentity.ForShopAsync(context, tenantId, input.ShopId, cancellationToken);
        if (identity is null)
            return Result<Output>.Failure(identityError!, identityCode ?? InvoiceIdentity.GstinMissing);

        var sale = new Sale
        {
            TenantId = tenantId,
            CashierUserId = input.CashierUserId,
            ShiftId = input.ShiftId,
            ShopId = input.ShopId,
            CounterId = input.CounterId,
            CustomerId = input.CustomerId,
            CustomerReference = input.CustomerReference?.Trim(),
            SubTotal = calc.SubTotal,
            ItemDiscountTotal = calc.ItemDiscountTotal,
            InvoiceDiscountType = input.InvoiceDiscountType,
            InvoiceDiscountValue = input.InvoiceDiscountValue,
            InvoiceDiscountAmount = calc.InvoiceDiscountAmount,
            TaxableTotal = calc.TaxableTotal,
            GstTotal = calc.GstTotal,
            GrandTotal = calc.GrandTotal
        };
        context.Sales.Add(sale);
        // C3 DEC-06: consume the approval token inside the same transaction.
        // If SaveChangesAsync at the end of the caller's handler fails, the
        // ConsumedAt update rolls back with it - no orphaned consumption.
        var approvalToken = input.ApprovalToken;
        if (approvalToken is not null)
        {
            approvalToken.ConsumedAt = DateTime.UtcNow;
            approvalToken.ReferenceEntityId = sale.Id;
            approvalToken.ReferenceEntityType = "Sale";
            sale.ManagerApprovalId = approvalToken.Id;
        }

        var saleItems = new List<SaleItem>();
        foreach (var line in calc.Lines)
        {
            var requestItem = input.Items.First(i => i.ProductVariantId == line.ProductVariantId);
            var variant = input.VariantMap[line.ProductVariantId];
            var listPrice = requestItem.ListUnitPrice ?? variant.SellingPrice; // W1 slice 7c
            var saleItem = new SaleItem
            {
                TenantId = tenantId,
                SaleId = sale.Id,
                ProductVariantId = line.ProductVariantId,
                Quantity = requestItem.Quantity,
                UnitPrice = requestItem.OverrideUnitPrice ?? listPrice,
                ListUnitPriceSnapshot = requestItem.OverrideUnitPrice.HasValue
                    ? listPrice
                    : null,
                RateSlotSnapshot = requestItem.RateSlot,   // W1 slice 7c
                RateNameSnapshot = requestItem.RateName,
                EnteredUnitCode = requestItem.Unit?.Code,  // W2 slice 4a
                EnteredUnitFactor = requestItem.Unit?.Factor,
                EnteredQuantity = requestItem.Unit?.EnteredQuantity,
                LineDiscountType = requestItem.LineDiscountType,
                LineDiscountValue = requestItem.LineDiscountValue,
                LineDiscountAmount = line.LineDiscountAmount,
                GstRate = line.GstRate,
                TaxInclusiveSnapshot = line.TaxInclusive,
                TaxableAmount = line.TaxableAmount,
                GstAmount = line.GstAmount,
                LineTotal = line.LineTotal,
                ProductNameSnapshot = variant.Product.Name,
                ProductCodeSnapshot = variant.Product.ProductCode,
                SkuSnapshot = variant.Sku,
                HsnCodeSnapshot = variant.Product.HsnCode,
                SizeSnapshot = variant.Size,
                ColorSnapshot = variant.Color,
                // C4 costing: capture cost basis at sale time. NULL if the stock
                // row's average is zero or missing (unknown cost) - do not invent
                // a cost. Margin reports label these rows as "cost basis unknown."
                UnitCostSnapshot = (variant.InventoryStock?.AverageCost ?? 0m) > 0m
                    ? variant.InventoryStock!.AverageCost
                    : null
            };
            saleItems.Add(saleItem);
            context.SaleItems.Add(saleItem);
        }

        var payment = new Payment
        {
            TenantId = tenantId,
            SaleId = sale.Id,
            TotalAmount = input.IsCreditSale ? input.Payments.Sum(p => p.Amount) : calc.GrandTotal
        };
        context.Payments.Add(payment);

        foreach (var p in input.Payments)
        {
            context.PaymentSplits.Add(new PaymentSplit
            {
                TenantId = tenantId,
                PaymentId = payment.Id,
                PaymentMode = p.PaymentMode,
                Amount = p.Amount,
                ReferenceNumber = p.ReferenceNumber?.Trim(),
                CashReceived = p.CashReceived,
                CashApplied = p.CashApplied,
                ChangeGiven = p.ChangeGiven,
                Operator = p.Operator?.Trim(),
                IsManual = true,
                ExchangeSaleReturnId = p.ExchangeSaleReturnId
            });
        }

        if (input.IsCreditSale && input.CreditPortion > 0m)
        {
            var customerLedger = new Domain.Entities.Customer.CustomerLedger
            {
                TenantId = tenantId,
                CustomerId = input.CustomerId!.Value,
                AmountDelta = input.CreditPortion,
                BalanceAfter = 0m,
                State = CustomerLedgerState.Posted,
                ReferenceType = "Sale",
                ReferenceId = sale.Id,
                PostedAt = DateTime.UtcNow,
                CreatedByUserId = input.CashierUserId,
                CreatedAt = DateTime.UtcNow,
            };
            context.CustomerLedgers.Add(customerLedger);

            if (input.CreditApprovalTokenId.HasValue)
                sale.CreditApprovalId = input.CreditApprovalTokenId.Value;
        }
        // C4 Phase D: redeem store credit for each split with PaymentMode = StoreCredit.
        // See C4 ADR 004 Section 6.2.
        foreach (var p in input.Payments.Where(p => p.PaymentMode == PaymentMode.StoreCredit))
        {
            if (!input.CustomerId.HasValue)
                return Result<Output>.Failure(
                    "Store-credit redemption requires an identified customer. Walk-in sales cannot redeem store credit.");

            await storeCredit.RedeemAsync(
                tenantId,
                input.CustomerId.Value,
                p.Amount,
                "Redemption",
                sale.Id,
                input.CashierUserId,
                cancellationToken);
        }

        var invoiceNumber = await invoiceNumberGenerator.GenerateNextInvoiceNumberAsync(cancellationToken);
        var istNow = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, IstZone);
        var invoice = new Invoice
        {
            TenantId = tenantId,
            SaleId = sale.Id,
            InvoiceNumber = invoiceNumber,
            InvoiceDate = DateOnly.FromDateTime(istNow),
            GrandTotal = calc.GrandTotal,
            SnapshotCapturedAt = DateTime.UtcNow,
            CustomerNameSnapshot = input.Customer?.Name,
            CustomerMobileSnapshot = input.Customer?.MobileNumber,
            CustomerAddressSnapshot = input.Customer?.Address,
            GstTypeSnapshot = identity.GstType,
            SupplierGstinSnapshot = identity.Gstin,
            LegalBusinessNameSnapshot = identity.SellerName
        };
        context.Invoices.Add(invoice);

        foreach (var saleItem in saleItems.OrderBy(s => s.ProductVariantId))
        {
            var now = DateTime.UtcNow;

            var rowsUpdated = await context.Database.ExecuteSqlInterpolatedAsync($@"
                UPDATE inventory_stocks
                SET ""QuantityOnHand"" = ""QuantityOnHand"" - {saleItem.Quantity},
                    ""TotalCostValue"" = COALESCE(""AverageCost"", 0) * (""QuantityOnHand"" - {saleItem.Quantity}),
                    ""LastUpdatedAt"" = {now},
                    ""UpdatedAt"" = {now}
                WHERE ""ProductVariantId"" = {saleItem.ProductVariantId}
                  AND ""TenantId"" = {tenantId}
                  AND ""QuantityOnHand"" >= {saleItem.Quantity}", cancellationToken);

            if (rowsUpdated == 0)
            {
                var v = input.VariantMap[saleItem.ProductVariantId];
                return Result<Output>.Failure(
                    $"Insufficient stock for {v.Product.Name} ({v.Sku}): requested {saleItem.Quantity}.");
            }

            var quantityAfter = await context.InventoryStocks
                .AsNoTracking()
                .Where(s => s.ProductVariantId == saleItem.ProductVariantId && s.TenantId == tenantId)
                .Select(s => s.QuantityOnHand)
                .FirstAsync(cancellationToken);
            var quantityBefore = quantityAfter + saleItem.Quantity;

            var ledgerEntry = new InventoryLedger
            {
                TenantId = tenantId,
                ProductVariantId = saleItem.ProductVariantId,
                MovementType = MovementType.Sale,
                // C4 costing: use SaleItem.UnitCostSnapshot (captured before
                // stock update) for consistency between sale line and ledger.
                // NULL when cost is unknown; reports label these rows.
                UnitCost = saleItem.UnitCostSnapshot,
                CostDelta = saleItem.UnitCostSnapshot.HasValue
                    ? -saleItem.Quantity * saleItem.UnitCostSnapshot.Value
                    : (decimal?)null,
                ReferenceId = sale.Id,
                QuantityBefore = quantityBefore,
                QuantityChange = -saleItem.Quantity,
                QuantityAfter = quantityAfter,
                Reason = $"Sale - {saleItem.Quantity} units sold (Invoice {invoiceNumber})",
                CreatedByUserId = input.CashierUserId,
                OccurredAt = DateTime.UtcNow
            };
            context.InventoryLedger.Add(ledgerEntry);

            context.SalesInventoryMovements.Add(new SalesInventoryMovement
            {
                TenantId = tenantId,
                SaleId = sale.Id,
                SaleItemId = saleItem.Id,
                ProductVariantId = saleItem.ProductVariantId,
                QuantityDeducted = saleItem.Quantity,
                InventoryLedgerId = ledgerEntry.Id
            });
        }

        auditLog.LogInTransaction(
            AuditAction.InvoiceGenerated,
            "Sale",
            $"Sale posted: invoice {invoiceNumber}, grand total {sale.GrandTotal:0.00}",
            sale.Id);

        // C4 P0-5: one audit row per overridden line, naming catalogue and sold price
        // and the approving token (the token row names the manager).
        foreach (var si in saleItems.Where(x => x.ListUnitPriceSnapshot.HasValue))
        {
            auditLog.LogInTransaction(
                AuditAction.SalePriceOverridden,
                "SaleItem",
                $"Price override on invoice {invoiceNumber}: {si.SkuSnapshot} sold at {si.UnitPrice:0.00} " +
                $"(catalogue {si.ListUnitPriceSnapshot!.Value:0.00}{(si.RateNameSnapshot is null ? "" : $", {si.RateNameSnapshot}")}), qty {si.Quantity}, approval token {sale.ManagerApprovalId}.",
                si.Id);
        }

        return Result<Output>.Success(new Output(sale, saleItems, invoice, invoiceNumber));
    }
}
