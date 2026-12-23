using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.Returns.Common;
using BoutiquePOS.Application.Features.Returns.ProcessReturn;
using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Returns.GetReturnQuote;

/// <summary>
/// C4 P0-1/P0-5: read-only preview of a return - the exact server-computed refund per
/// line (taxable + GST from the posted sale line) and whether the cashier needs manager
/// approval. ProcessReturn recomputes under lock; this quote is advisory only.
/// </summary>
public class GetReturnQuote_Query : IRequest<Result<GetReturnQuote_Response>>
{
    public Guid OriginalSaleId { get; set; }
    public List<ReturnItemInput> Items { get; set; } = new();
}

public class GetReturnQuote_Line
{
    public Guid SaleItemId { get; set; }
    public string Sku { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public decimal SoldQuantity { get; set; }
    public decimal PreviouslyReturnedQuantity { get; set; }
    public decimal ReturnQuantity { get; set; }
    public decimal TaxableAmount { get; set; }
    public decimal GstAmount { get; set; }
    public decimal RefundAmount { get; set; }
}

public class GetReturnQuote_Response
{
    public Guid OriginalSaleId { get; set; }
    public List<GetReturnQuote_Line> Lines { get; set; } = new();
    public decimal TotalTaxable { get; set; }
    public decimal TotalGst { get; set; }
    public decimal TotalRefundable { get; set; }
    /// <summary>W5.1-0c (F-47): the part that will lower what the customer still owes on this bill.</summary>
    public decimal DuesLowered { get; set; }
    /// <summary>W5.1-0c (F-47): the money that can be paid back or used as exchange credit.</summary>
    public decimal MoneyRefundable { get; set; }
    public decimal CashierReturnApprovalLimit { get; set; }
    /// <summary>True when the CURRENT user is a cashier and the total exceeds the limit.</summary>
    public bool ApprovalRequired { get; set; }
}

public class GetReturnQuote_Validator : AbstractValidator<GetReturnQuote_Query>
{
    public GetReturnQuote_Validator()
    {
        RuleFor(x => x.OriginalSaleId).NotEmpty();
        RuleFor(x => x.Items).NotEmpty();
        RuleForEach(x => x.Items).ChildRules(i =>
        {
            i.RuleFor(x => x.SaleItemId).NotEmpty();
            i.RuleFor(x => x.ReturnQuantity).GreaterThan(0);
        });
    }
}

public class GetReturnQuote_Handler : IRequestHandler<GetReturnQuote_Query, Result<GetReturnQuote_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public GetReturnQuote_Handler(IAppDbContext context, ITenantContext tenant, ICurrentUserContext user)
    {
        _context = context; _tenant = tenant; _user = user;
    }

    public async Task<Result<GetReturnQuote_Response>> Handle(
        GetReturnQuote_Query request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        var sale = await _context.Sales
            .AsNoTracking()
            .Include(s => s.Items).ThenInclude(i => i.ProductVariant).ThenInclude(v => v.Product)
            .FirstOrDefaultAsync(s => s.Id == request.OriginalSaleId && s.TenantId == tenantId,
                                 cancellationToken);
        if (sale is null)
            return Result<GetReturnQuote_Response>.Failure("Sale not found or does not belong to this store.");

        // W2 slice 2a: a sale of a shop is visible only to users who can see that shop.
        if (!await BoutiquePOS.Application.Features.Organization.ShopScopeService.CanViewRecordAsync(
                _context, tenantId, _user.UserId, _user.Role, sale.ShopId, cancellationToken))
            return Result<GetReturnQuote_Response>.Failure("Sale not found or does not belong to this store.");

        var quoteResult = await ReturnQuoteBuilder.BuildAsync(
            _context, tenantId, sale, request.Items, cancellationToken);
        if (!quoteResult.IsSuccess)
            return Result<GetReturnQuote_Response>.Failure(quoteResult.Error!);
        var quote = quoteResult.Data!;

        var config = await _context.ShopConfigurations.AsNoTracking()
            .FirstOrDefaultAsync(c => c.TenantId == tenantId, cancellationToken)
            ?? new ShopConfiguration();

        // W5.1-0c (F-47): on a bill the customer still owes on, the return lowers the dues first.
        var owed = await CreditReturnRule.OutstandingAsync(_context, tenantId, sale.Id, lockRows: false, cancellationToken);
        var duesLowered = Math.Min(quote.TotalRefundable, owed.Amount);

        return Result<GetReturnQuote_Response>.Success(new GetReturnQuote_Response
        {
            OriginalSaleId  = sale.Id,
            Lines = quote.Lines.Select(l => new GetReturnQuote_Line
            {
                SaleItemId                 = l.SaleItemId,
                Sku                        = l.SaleItem.SkuSnapshot ?? l.SaleItem.ProductVariant?.Sku ?? string.Empty,
                ProductName                = l.SaleItem.ProductNameSnapshot ?? l.SaleItem.ProductVariant?.Product?.Name ?? string.Empty,
                SoldQuantity               = l.SaleItem.Quantity,
                PreviouslyReturnedQuantity = l.PreviouslyReturnedQuantity,
                ReturnQuantity             = l.ReturnQuantity,
                TaxableAmount              = l.Allocation.TaxableAmount,
                GstAmount                  = l.Allocation.GstAmount,
                RefundAmount               = l.Allocation.RefundAmount,
            }).ToList(),
            TotalTaxable               = quote.TotalTaxable,
            TotalGst                   = quote.TotalGst,
            TotalRefundable            = quote.TotalRefundable,
            DuesLowered                = duesLowered,
            MoneyRefundable            = quote.TotalRefundable - duesLowered,
            CashierReturnApprovalLimit = config.CashierReturnApprovalLimit,
            ApprovalRequired           = RoleNames.IsCashierOnly(_user.Role)
                                         && quote.TotalRefundable > config.CashierReturnApprovalLimit,
        });
    }
}
