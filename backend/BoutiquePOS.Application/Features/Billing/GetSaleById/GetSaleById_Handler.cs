using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Billing.GetSaleById;

public class GetSaleById_Query : IRequest<Result<GetSaleById_Response>>
{
    public Guid SaleId { get; set; }
}

public class GetSaleById_ItemResponse
{
    public string ProductName { get; set; } = string.Empty;
    public string Sku { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal LineDiscountAmount { get; set; }
    public decimal TaxableAmount { get; set; }
    public decimal GstRate { get; set; }
    public decimal GstAmount { get; set; }
    public decimal LineTotal { get; set; }
    public string? ProductCode { get; set; }
    public string? HsnCode { get; set; }
    public string? Size { get; set; }
    public string? Color { get; set; }
}

public class GetSaleById_PaymentResponse
{
    public string PaymentMode { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string? ReferenceNumber { get; set; }
}

public class GetSaleById_Response
{
    public Guid SaleId { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    public DateTime InvoiceDate { get; set; }
    public string? CustomerReference { get; set; }

    /// <summary>C1 (ADR-005, proposed): false for invoices that predate snapshots.</summary>
    public bool SnapshotAvailable { get; set; }
    public string? CustomerName { get; set; }
    public string? CustomerMobile { get; set; }
    public string? CustomerAddress { get; set; }
    public List<GetSaleById_ItemResponse> Items { get; set; } = new();
    public decimal SubTotal { get; set; }
    public decimal ItemDiscountTotal { get; set; }
    public decimal InvoiceDiscountAmount { get; set; }
    public decimal TaxableTotal { get; set; }
    public decimal GstTotal { get; set; }
    public decimal GrandTotal { get; set; }
    public List<GetSaleById_PaymentResponse> Payments { get; set; } = new();

    // C4 P0-5: set when the sale was voided; receipts/screens must show it as VOID.
    public DateTime? VoidedAt { get; set; }
    public string? VoidReason { get; set; }
}

public class GetSaleById_Handler : IRequestHandler<GetSaleById_Query, Result<GetSaleById_Response>>
{
    private const string SnapshotUnavailable = "Snapshot unavailable";

    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserContext? _user;

    // W2 slice 2a: the user is optional only so existing unit tests can build the handler without it;
    // the application always supplies it.
    public GetSaleById_Handler(IAppDbContext context, ITenantContext tenantContext, ICurrentUserContext? user = null)
    {
        _context = context;
        _tenantContext = tenantContext;
        _user = user;
    }

    public async Task<Result<GetSaleById_Response>> Handle(
        GetSaleById_Query request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        var sale = await _context.Sales
            .Include(s => s.Items)
            .Include(s => s.Invoice)
            .Include(s => s.Payment).ThenInclude(p => p!.Splits)
            .FirstOrDefaultAsync(s => s.Id == request.SaleId && s.TenantId == tenantId, cancellationToken);

        if (sale is null || sale.Invoice is null)
            return Result<GetSaleById_Response>.Failure("Sale not found.");

        // W2 slice 2a: a sale of a shop is visible only to users who can see that shop.
        if (_user is not null && !await BoutiquePOS.Application.Features.Organization.ShopScopeService.CanViewRecordAsync(
                _context, tenantId, _user.UserId, _user.Role, sale.ShopId, cancellationToken))
            return Result<GetSaleById_Response>.Failure("Sale not found.");

        var voidReason = sale.VoidedAt is null
            ? null
            : await _context.SaleVoids
                .Where(v => v.SaleId == sale.Id && v.TenantId == tenantId)
                .Select(v => v.Reason)
                .FirstOrDefaultAsync(cancellationToken);

        return Result<GetSaleById_Response>.Success(new GetSaleById_Response
        {
            SaleId = sale.Id,
            InvoiceNumber = sale.Invoice.InvoiceNumber,
            InvoiceDate = sale.Invoice.InvoiceDate.ToDateTime(TimeOnly.MinValue),
            CustomerReference = sale.CustomerReference,
            SnapshotAvailable = sale.Invoice.SnapshotCapturedAt != null,
            CustomerName = sale.Invoice.CustomerNameSnapshot,
            CustomerMobile = sale.Invoice.CustomerMobileSnapshot,
            CustomerAddress = sale.Invoice.CustomerAddressSnapshot,
            Items = sale.Items.Select(i => new GetSaleById_ItemResponse
            {
                // C1 (ADR-005, proposed): snapshot only. Lines that predate snapshots are never rebuilt from current masters.
                ProductName = i.ProductNameSnapshot ?? SnapshotUnavailable,
                Sku = i.SkuSnapshot ?? SnapshotUnavailable,
                ProductCode = i.ProductCodeSnapshot,
                HsnCode = i.HsnCodeSnapshot,
                Size = i.SizeSnapshot,
                Color = i.ColorSnapshot,
                Quantity = i.Quantity,
                UnitPrice = i.UnitPrice,
                LineDiscountAmount = i.LineDiscountAmount,
                TaxableAmount = i.TaxableAmount,
                GstRate = i.GstRate,
                GstAmount = i.GstAmount,
                LineTotal = i.LineTotal
            }).ToList(),
            SubTotal = sale.SubTotal,
            ItemDiscountTotal = sale.ItemDiscountTotal,
            InvoiceDiscountAmount = sale.InvoiceDiscountAmount,
            TaxableTotal = sale.TaxableTotal,
            GstTotal = sale.GstTotal,
            GrandTotal = sale.GrandTotal,
            VoidedAt = sale.VoidedAt,
            VoidReason = voidReason,
            Payments = sale.Payment?.Splits.Select(s => new GetSaleById_PaymentResponse
            {
                PaymentMode = s.PaymentMode.ToString(),
                Amount = s.Amount,
                ReferenceNumber = s.ReferenceNumber
            }).ToList() ?? new()
        });
    }
}
