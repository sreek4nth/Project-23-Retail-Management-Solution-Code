using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.GstInvoice.Get;

public class GetGstInvoice_Query : IRequest<Result<GetGstInvoice_Response>>
{
    public Guid SaleId { get; set; }
}

public class GstInvoiceLineItem
{
    public string ProductName { get; set; } = string.Empty;
    public string Sku { get; set; } = string.Empty;
    public string HsnCode { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
    // W2 slice 4a (GAP-W1-026): unit the line was sold in, as saved on the line (null = base unit).
    public string? EnteredUnitCode { get; set; }
    public decimal? EnteredUnitFactor { get; set; }
    public decimal? EnteredQuantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal LineDiscountAmount { get; set; }
    public decimal TaxableAmount { get; set; }
    public decimal GstRatePercent { get; set; }
    public decimal TotalGstAmount { get; set; }
    public decimal CgstRate { get; set; }
    public decimal CgstAmount { get; set; }
    public decimal SgstRate { get; set; }
    public decimal SgstAmount { get; set; }
    public decimal IgstRate { get; set; }
    public decimal IgstAmount { get; set; }
    public decimal LineTotal { get; set; }
}

public class GstPaymentLine
{
    public string PaymentMode { get; set; } = string.Empty;
    public decimal Amount { get; set; }
}

public class GetGstInvoice_Response
{
    public Guid SaleId { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    public string InvoiceDate { get; set; } = string.Empty;
    /// <summary>W2 slice 1 (GAP-W0-006): when the invoice was posted (UTC). InvoiceDate has no time.</summary>
    public DateTime PostedAt { get; set; }
    public string? GstType { get; set; }
    public string SupplierGstin { get; set; } = string.Empty;
    public string LegalBusinessName { get; set; } = string.Empty;
    public string? CustomerName { get; set; }
    public List<GstInvoiceLineItem> Items { get; set; } = new();
    public decimal SubTotal { get; set; }
    public decimal ItemDiscountTotal { get; set; }
    public decimal InvoiceDiscountAmount { get; set; }
    public decimal TaxableTotal { get; set; }
    public decimal TotalCgst { get; set; }
    public decimal TotalSgst { get; set; }
    public decimal TotalIgst { get; set; }
    public decimal TotalGst { get; set; }
    public decimal GrandTotal { get; set; }
    public List<GstPaymentLine> Payments { get; set; } = new();
    public DateTime? CancelledAt { get; set; }
}

public class GetGstInvoice_Handler
    : IRequestHandler<GetGstInvoice_Query, Result<GetGstInvoice_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext? _user;

    // W2 slice 2a: the user is optional only so existing unit tests can build the handler without it.
    public GetGstInvoice_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext? user = null)
    {
        _db = db;
        _tenant = tenant;
        _user = user;
    }

    public async Task<Result<GetGstInvoice_Response>> Handle(
        GetGstInvoice_Query query, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        var sale = await _db.Sales
            .Include(s => s.Items)
            .Include(s => s.Payment)
                .ThenInclude(p => p!.Splits)
            .Include(s => s.Invoice)
            .FirstOrDefaultAsync(
                s => s.Id == query.SaleId && s.TenantId == tenantId,
                cancellationToken);

        if (sale is null)
            return Result<GetGstInvoice_Response>.Failure("Sale not found.");

        // W2 slice 2a: invoices of a shop are visible only to users who can see that shop.
        if (_user is not null && !await BoutiquePOS.Application.Features.Organization.ShopScopeService.CanViewRecordAsync(
                _db, tenantId, _user.UserId, _user.Role, sale.ShopId, cancellationToken))
            return Result<GetGstInvoice_Response>.Failure("Sale not found.");

        var invoice = sale.Invoice;
        if (invoice is null)
            return Result<GetGstInvoice_Response>.Failure(
                "Invoice not generated for this sale.");

        var gstType = invoice.GstTypeSnapshot?.ToString();
        var isIntrastate = gstType == "Intrastate";
        var isInterstate = gstType == "Interstate";

        var lineItems = sale.Items.Select(item =>
        {
            decimal cgstRate = 0m;
            decimal cgstAmount = 0m;
            decimal sgstRate = 0m;
            decimal sgstAmount = 0m;
            decimal igstRate = 0m;
            decimal igstAmount = 0m;

            if (isIntrastate)
            {
                cgstRate = item.GstRate / 2m;
                sgstRate = item.GstRate - cgstRate;
                cgstAmount = Math.Round(
                    item.GstAmount / 2m, 2, MidpointRounding.AwayFromZero);
                sgstAmount = item.GstAmount - cgstAmount;
            }
            else if (isInterstate)
            {
                igstRate = item.GstRate;
                igstAmount = item.GstAmount;
            }

            return new GstInvoiceLineItem
            {
                ProductName = item.ProductNameSnapshot ?? "Historical item details unavailable",
                Sku = item.SkuSnapshot ?? string.Empty,
                HsnCode = item.HsnCodeSnapshot ?? string.Empty,
                Quantity = item.Quantity,
                EnteredUnitCode = item.EnteredUnitCode,
                EnteredUnitFactor = item.EnteredUnitFactor,
                EnteredQuantity = item.EnteredQuantity,
                UnitPrice = item.UnitPrice,
                LineDiscountAmount = item.LineDiscountAmount,
                TaxableAmount = item.TaxableAmount,
                GstRatePercent = item.GstRate,
                TotalGstAmount = item.GstAmount,
                CgstRate = cgstRate,
                CgstAmount = cgstAmount,
                SgstRate = sgstRate,
                SgstAmount = sgstAmount,
                IgstRate = igstRate,
                IgstAmount = igstAmount,
                LineTotal = item.LineTotal
            };
        }).ToList();

        var payments = sale.Payment?.Splits
            .Select(payment => new GstPaymentLine
            {
                PaymentMode = payment.PaymentMode.ToString(),
                Amount = payment.Amount
            }).ToList() ?? new List<GstPaymentLine>();

        var totalCgst = lineItems.Sum(item => item.CgstAmount);
        var totalSgst = lineItems.Sum(item => item.SgstAmount);
        var totalIgst = lineItems.Sum(item => item.IgstAmount);

        return Result<GetGstInvoice_Response>.Success(new GetGstInvoice_Response
        {
            SaleId = sale.Id,
            CancelledAt = sale.VoidedAt,
            InvoiceNumber = invoice.InvoiceNumber,
            InvoiceDate = invoice.InvoiceDate.ToString("yyyy-MM-dd"),
            PostedAt = DateTime.SpecifyKind(invoice.CreatedAt, DateTimeKind.Utc),
            GstType = gstType,
            SupplierGstin = invoice.SupplierGstinSnapshot ?? string.Empty,
            LegalBusinessName = invoice.LegalBusinessNameSnapshot ?? string.Empty,
            CustomerName = invoice.SnapshotCapturedAt.HasValue
                ? invoice.CustomerNameSnapshot
                : null,
            Items = lineItems,
            SubTotal = sale.SubTotal,
            ItemDiscountTotal = sale.ItemDiscountTotal,
            InvoiceDiscountAmount = sale.InvoiceDiscountAmount,
            TaxableTotal = sale.TaxableTotal,
            TotalCgst = totalCgst,
            TotalSgst = totalSgst,
            TotalIgst = totalIgst,
            TotalGst = sale.Items.Sum(item => item.GstAmount),
            GrandTotal = invoice.GrandTotal,
            Payments = payments
        });
    }
}