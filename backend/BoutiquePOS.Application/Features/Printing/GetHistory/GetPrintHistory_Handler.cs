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
}

public class GetPrintHistory_Handler
    : IRequestHandler<GetPrintHistory_Query, Result<List<PrintHistory_Response>>>
{
    private readonly IAppDbContext  _db;
    private readonly ITenantContext _tenant;

    public GetPrintHistory_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db = db; _tenant = tenant;
    }

    public async Task<Result<List<PrintHistory_Response>>> Handle(
        GetPrintHistory_Query query,
        CancellationToken     cancellationToken)
    {
        var tenantId = _tenant.TenantId;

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
                })
            .ToListAsync(cancellationToken);

        return Result<List<PrintHistory_Response>>.Success(logs);
    }
}