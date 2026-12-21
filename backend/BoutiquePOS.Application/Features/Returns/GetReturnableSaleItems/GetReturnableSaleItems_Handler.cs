using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.Returns.Common;
using BoutiquePOS.Application.Features.Returns.ProcessReturn;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Returns.GetReturnableSaleItems;

// -- Query + Response -------------------------------------------------------

public class GetReturnableSaleItems_Query : IRequest<Result<GetReturnableSaleItems_Response>>
{
    public Guid SaleId { get; set; }
    public string? InvoiceNumber { get; set; }
}

public class ReturnableItem
{
    public Guid SaleItemId { get; set; }
    public Guid ProductVariantId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string Sku { get; set; } = string.Empty;
    public string? Size { get; set; }
    public string? Color { get; set; }
    public decimal SoldQuantity { get; set; }
    public decimal AlreadyReturnedQuantity { get; set; }
    public decimal ReturnableQuantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal MaxRefundableAmount { get; set; }
    // W2 slice 4b: the unit the line was sold in (null = base unit), so the return screen can count
    // in that unit. Quantities above stay in the base unit.
    public string? SaleUnitCode { get; set; }
    public decimal? SaleUnitFactor { get; set; }
}

public class GetReturnableSaleItems_Response
{
    public Guid SaleId { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    public DateTime SaleDate { get; set; }
    public string? CustomerName { get; set; }
    public decimal OriginalTotal { get; set; }
    public List<ReturnableItem> Items { get; set; } = new();
    public decimal MaxTotalRefundable { get; set; }
}

// -- Handler ----------------------------------------------------------------

public class GetReturnableSaleItems_Handler
    : IRequestHandler<GetReturnableSaleItems_Query, Result<GetReturnableSaleItems_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserContext? _user;

    public GetReturnableSaleItems_Handler(IAppDbContext context, ITenantContext tenantContext, ICurrentUserContext? user = null)
    {
        _context = context;
        _tenantContext = tenantContext;
        _user = user;
    }

    public async Task<Result<GetReturnableSaleItems_Response>> Handle(
        GetReturnableSaleItems_Query request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        // 1. Resolve the sale - by InvoiceNumber if provided, otherwise by SaleId
        Sale? sale;

        if (!string.IsNullOrEmpty(request.InvoiceNumber))
        {
            var invoice = await _context.Invoices
                .FirstOrDefaultAsync(
                    i => i.InvoiceNumber == request.InvoiceNumber && i.TenantId == tenantId,
                    cancellationToken);

            if (invoice is null)
                return Result<GetReturnableSaleItems_Response>.Failure(
                    $"Invoice '{request.InvoiceNumber}' not found.");

            sale = await _context.Sales
                .Include(s => s.Items)
                    .ThenInclude(i => i.ProductVariant)
                        .ThenInclude(v => v.Product)
                .Include(s => s.Invoice)
                .Include(s => s.Customer)
                .FirstOrDefaultAsync(
                    s => s.Id == invoice.SaleId && s.TenantId == tenantId,
                    cancellationToken);
        }
        else
        {
            sale = await _context.Sales
                .Include(s => s.Items)
                    .ThenInclude(i => i.ProductVariant)
                        .ThenInclude(v => v.Product)
                .Include(s => s.Invoice)
                .Include(s => s.Customer)
                .FirstOrDefaultAsync(
                    s => s.Id == request.SaleId && s.TenantId == tenantId,
                    cancellationToken);
        }

        if (sale is null)
            return Result<GetReturnableSaleItems_Response>.Failure("Sale not found.");

        // W2 slice 2a: a sale of a shop is visible only to users who can see that shop.
        if (_user is not null && !await BoutiquePOS.Application.Features.Organization.ShopScopeService.CanViewRecordAsync(
                _context, tenantId, _user.UserId, _user.Role, sale.ShopId, cancellationToken))
            return Result<GetReturnableSaleItems_Response>.Failure("Sale not found.");

        // 2. Load previously returned quantities for items in this sale
        var saleItemIds = sale.Items.Select(i => i.Id).ToList();

        var alreadyReturnedMap = await _context.SaleReturnItems
            .Where(ri => ri.TenantId == tenantId && saleItemIds.Contains(ri.OriginalSaleItemId))
            .GroupBy(ri => ri.OriginalSaleItemId)
            .Select(g => new { SaleItemId = g.Key, TotalReturned = g.Sum(ri => ri.ReturnQuantity) })
            .ToDictionaryAsync(x => x.SaleItemId, x => x.TotalReturned, cancellationToken);

        // 2b. C4 P0-1: the remaining refundable value per line is the allocated residual of
        //     the ORIGINAL POSTED line for its full remaining quantity (discounts and GST as
        //     sold) - the same computation ProcessReturn uses - not returnableQty x UnitPrice.
        var remainingInputs = sale.Items
            .Select(i => new ReturnItemInput
            {
                SaleItemId     = i.Id,
                ReturnQuantity = i.Quantity - alreadyReturnedMap.GetValueOrDefault(i.Id, 0)
            })
            .Where(x => x.ReturnQuantity > 0)
            .ToList();
        var remainingValue = new Dictionary<Guid, decimal>();
        if (remainingInputs.Count > 0)
        {
            var quote = await ReturnQuoteBuilder.BuildAsync(
                _context, tenantId, sale, remainingInputs, cancellationToken);
            if (!quote.IsSuccess)
                return Result<GetReturnableSaleItems_Response>.Failure(quote.Error!);
            remainingValue = quote.Data!.Lines.ToDictionary(l => l.SaleItemId, l => l.Allocation.RefundAmount);
        }

        // 3. Build returnable item list (only include items with quantity still returnable)
        var returnableItems = sale.Items
            .Select(i =>
            {
                var alreadyReturned = alreadyReturnedMap.GetValueOrDefault(i.Id, 0);
                var returnableQty = i.Quantity - alreadyReturned;
                return new ReturnableItem
                {
                    SaleItemId              = i.Id,
                    ProductVariantId        = i.ProductVariantId,
                    ProductName             = i.ProductVariant.Product.Name,
                    Sku                     = i.ProductVariant.Sku,
                    Size                    = i.ProductVariant.Size,
                    Color                   = i.ProductVariant.Color,
                    SoldQuantity            = i.Quantity,
                    AlreadyReturnedQuantity = alreadyReturned,
                    ReturnableQuantity      = returnableQty,
                    UnitPrice               = i.UnitPrice,
                    MaxRefundableAmount     = remainingValue.GetValueOrDefault(i.Id, 0m),
                    SaleUnitCode            = i.EnteredUnitCode,
                    SaleUnitFactor          = i.EnteredUnitFactor
                };
            })
            .Where(ri => ri.ReturnableQuantity > 0)   // exclude fully-returned items
            .ToList();

        return Result<GetReturnableSaleItems_Response>.Success(new GetReturnableSaleItems_Response
        {
            SaleId              = sale.Id,
            InvoiceNumber       = sale.Invoice?.InvoiceNumber ?? string.Empty,
            SaleDate            = sale.CreatedAt,
            CustomerName        = sale.Customer?.Name,
            OriginalTotal       = sale.GrandTotal,
            Items               = returnableItems,
            MaxTotalRefundable  = returnableItems.Sum(i => i.MaxRefundableAmount)
        });
    }
}