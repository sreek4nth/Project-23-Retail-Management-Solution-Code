using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Printing.GetHistory;

public class GetPrintHistory_Query : IRequest<Result<List<PrintHistory_Response>>>
{
    public Guid SaleId { get; set; }
}

public class PrintHistory_Response
{
    public Guid     Id                 { get; set; }
    public Guid     InvoiceId          { get; set; }
    public string   PrintedByUserName  { get; set; } = string.Empty;
    public DateTime PrintedAt          { get; set; }
    public string   PrintType          { get; set; } = string.Empty;
    public string   ReceiptFormat      { get; set; } = string.Empty;
    // W5 slice 3: copy number (empty for prints made before W5-3) and the reason typed for a reprint.
    public int?     CopyNumber         { get; set; }
    public string?  Reason             { get; set; }
}

public class GetPrintHistory_Handler
    : IRequestHandler<GetPrintHistory_Query, Result<List<PrintHistory_Response>>>
{
    private readonly IAppDbContext  _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext? _user;

    public GetPrintHistory_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext? user = null)
    {
        _db = db; _tenant = tenant; _user = user;
    }

    public async Task<Result<List<PrintHistory_Response>>> Handle(
        GetPrintHistory_Query query,
        CancellationToken     cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        // W5 slice 3: only a user who can see the bill's shop sees its print history.
        var shopId = await _db.Sales.Where(s => s.Id == query.SaleId && s.TenantId == tenantId).Select(s => s.ShopId).FirstOrDefaultAsync(cancellationToken);
        if (_user is not null && !await BoutiquePOS.Application.Features.Organization.ShopScopeService.CanViewRecordAsync(
                _db, tenantId, _user.UserId, _user.Role, shopId, cancellationToken))
            return Result<List<PrintHistory_Response>>.Failure("Invoice not found.");

        // Get invoice id for this sale
        var invoiceId = await _db.Invoices
            .Where(i => i.SaleId == query.SaleId && i.TenantId == tenantId)
            .Select(i => i.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (invoiceId == Guid.Empty)
            return Result<List<PrintHistory_Response>>.Failure("Invoice not found.");

        // Get print logs joined with user names
        var logs = await _db.InvoicePrintLogs
            .Where(p => p.InvoiceId == invoiceId && p.TenantId == tenantId)
            .OrderByDescending(p => p.PrintedAt)
            .Join(_db.Users,
                log  => log.PrintedByUserId,
                user => user.Id,
                (log, user) => new PrintHistory_Response
                {
                    Id                = log.Id,
                    InvoiceId         = log.InvoiceId,
                    PrintedByUserName = user.FullName,
                    PrintedAt         = log.PrintedAt,
                    PrintType         = log.PrintType,
                    ReceiptFormat     = log.ReceiptFormat,
                    CopyNumber        = log.CopyNumber,
                    Reason            = log.Reason,
                })
            .ToListAsync(cancellationToken);

        return Result<List<PrintHistory_Response>>.Success(logs);
    }
}