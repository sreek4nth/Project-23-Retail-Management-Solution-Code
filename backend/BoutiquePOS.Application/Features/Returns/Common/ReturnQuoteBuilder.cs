using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Returns.ProcessReturn;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Returns.Common;

/// <summary>
/// C4 P0-1 / P0-2 / P0-5: the single server-side source of a return's eligibility and
/// refundable amounts. Used by ProcessReturn_Handler (inside its FOR UPDATE
/// transaction), by the return quote query (UI preview) and by the return-limit
/// approval-token request (so the manager approves exactly the server-computed total).
///
///   - Request rows are consolidated by original SaleItemId (P0-2): eligibility is
///     checked on the TOTAL requested per sale line, never per request row.
///   - Amounts come from the original POSTED sale line via ReturnAllocator (P0-1).
///   - Prior returns are read from SaleReturnItems. Legacy rows without tax snapshots
///     fall back to the rounded proportional share of the posted line.
/// The builder never writes.
/// </summary>
public static class ReturnQuoteBuilder
{
    public record QuoteLine(
        Guid SaleItemId,
        SaleItem SaleItem,
        decimal ReturnQuantity,
        decimal PreviouslyReturnedQuantity,
        ReturnAllocator.Allocation Allocation);

    public record Quote(
        Guid OriginalSaleId,
        IReadOnlyList<QuoteLine> Lines,
        decimal TotalTaxable,
        decimal TotalGst,
        decimal TotalRefundable);

    /// <param name="sale">Sale loaded with Items (tenant-scoped by the caller).</param>
    public static async Task<Result<Quote>> BuildAsync(
        IAppDbContext context,
        Guid tenantId,
        Sale sale,
        IEnumerable<ReturnItemInput> requestItems,
        CancellationToken cancellationToken)
    {
        // C4 P0-5: a voided sale cannot be returned or exchanged. Read from the
        // database (not the caller's possibly stale entity): ProcessReturn and
        // ProcessExchange call this after locking the sale's item rows, and VoidSale
        // locks the same rows, so a void that committed first is always seen here.
        var voided = await context.Sales
            .AnyAsync(s => s.Id == sale.Id && s.TenantId == tenantId && s.VoidedAt != null, cancellationToken);
        if (voided)
            return Result<Quote>.Failure("This sale has been voided and cannot be returned or exchanged.");

        // P0-2: consolidate by SaleItemId, preserving first-appearance order.
        var requested = requestItems
            .GroupBy(i => i.SaleItemId)
            .Select(g => (SaleItemId: g.Key, Quantity: g.Sum(x => x.ReturnQuantity)))
            .ToList();

        if (requested.Count == 0)
            return Result<Quote>.Failure("At least one item is required for a return.");

        var saleItemMap = sale.Items.ToDictionary(i => i.Id);
        var saleItemIds = saleItemMap.Keys.ToList();

        var priorRows = await context.SaleReturnItems
            .Where(ri => ri.TenantId == tenantId && saleItemIds.Contains(ri.OriginalSaleItemId))
            .Select(ri => new
            {
                ri.OriginalSaleItemId,
                ri.ReturnQuantity,
                ri.TaxableAmountSnapshot,
                ri.GstAmountSnapshot
            })
            .ToListAsync(cancellationToken);

        var priorMap = priorRows
            .GroupBy(r => r.OriginalSaleItemId)
            .ToDictionary(g => g.Key, g =>
            {
                var line = saleItemMap[g.Key];
                return new ReturnAllocator.PriorReturns(
                    g.Sum(r => r.ReturnQuantity),
                    g.Sum(r => r.TaxableAmountSnapshot ?? LegacyShare(line.TaxableAmount, line.Quantity, r.ReturnQuantity)),
                    g.Sum(r => r.GstAmountSnapshot     ?? LegacyShare(line.GstAmount,     line.Quantity, r.ReturnQuantity)));
            });

        var lines = new List<QuoteLine>();
        foreach (var (saleItemId, quantity) in requested)
        {
            if (!saleItemMap.TryGetValue(saleItemId, out var saleItem))
                return Result<Quote>.Failure(
                    $"Sale item {saleItemId} does not belong to this invoice.");

            if (quantity <= 0m)
                return Result<Quote>.Failure("Return quantity must be greater than zero.");

            var prior = priorMap.GetValueOrDefault(saleItemId, ReturnAllocator.PriorReturns.None);
            var returnable = saleItem.Quantity - prior.Quantity;

            if (quantity > returnable)
                return Result<Quote>.Failure(
                    $"Cannot return {quantity} units of {saleItem.SkuSnapshot ?? saleItem.ProductVariant?.Sku ?? saleItemId.ToString()} " +
                    $"(total requested for this line). Maximum returnable quantity is {returnable}.");

            var allocation = ReturnAllocator.Allocate(
                new ReturnAllocator.PostedLine(saleItem.Quantity, saleItem.TaxableAmount, saleItem.GstAmount),
                prior,
                quantity);

            lines.Add(new QuoteLine(saleItemId, saleItem, quantity, prior.Quantity, allocation));
        }

        return Result<Quote>.Success(new Quote(
            sale.Id,
            lines,
            lines.Sum(l => l.Allocation.TaxableAmount),
            lines.Sum(l => l.Allocation.GstAmount),
            lines.Sum(l => l.Allocation.RefundAmount)));
    }

    private static decimal LegacyShare(decimal posted, decimal soldQty, decimal qty) =>
        soldQty > 0m ? ReturnAllocator.Round(posted * qty / soldQty) : 0m;
}
