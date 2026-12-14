using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.GstInvoice.Get;
using BoutiquePOS.Domain.Entities.Printing;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Printing.PrintInvoice;

public class PrintInvoice_Command : IRequest<Result<PrintInvoice_Response>>
{
    public Guid   SaleId        { get; set; }
    public string ReceiptFormat { get; set; } = "Thermal";
}

public class PrintInvoice_Response
{
    public Guid                  PrintLogId { get; set; }
    public string                PrintType  { get; set; } = "Original";
    public GetGstInvoice_Response Invoice   { get; set; } = null!;
}

public class PrintInvoice_Handler
    : IRequestHandler<PrintInvoice_Command, Result<PrintInvoice_Response>>
{
    private readonly IAppDbContext       _db;
    private readonly ITenantContext      _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService    _audit;
    private readonly IMediator           _mediator;

    public PrintInvoice_Handler(
        IAppDbContext db, ITenantContext tenant,
        ICurrentUserContext user, IAuditLogService audit,
        IMediator mediator)
    {
        _db = db; _tenant = tenant;
        _user = user; _audit = audit;
        _mediator = mediator;
    }

    public async Task<Result<PrintInvoice_Response>> Handle(
        PrintInvoice_Command command,
        CancellationToken    cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        // Find invoice for this sale
        var invoice = await _db.Invoices
            .FirstOrDefaultAsync(
                i => i.SaleId == command.SaleId && i.TenantId == tenantId,
                cancellationToken);

        if (invoice is null)
            return Result<PrintInvoice_Response>.Failure(
                "Invoice not found for this sale.");

        // Determine Original vs Reprint
        var hasPrior = await _db.InvoicePrintLogs
            .AnyAsync(
                p => p.InvoiceId == invoice.Id && p.TenantId == tenantId,
                cancellationToken);

        var printType = hasPrior ? "Reprint" : "Original";

        // Log the print event
        var log = new InvoicePrintLog
        {
            TenantId        = tenantId,
            InvoiceId       = invoice.Id,
            PrintedByUserId = _user.UserId,
            PrintedAt       = DateTime.UtcNow,
            PrintType       = printType,
            ReceiptFormat   = command.ReceiptFormat,
        };

        _db.InvoicePrintLogs.Add(log);
        await _db.SaveChangesAsync(cancellationToken);

        // Audit
        await _audit.LogAsync(
            printType == "Reprint"
                ? AuditAction.InvoiceReprinted
                : AuditAction.InvoicePrinted,
            "Invoice",
            $"Invoice {invoice.InvoiceNumber} {printType.ToLower()}ed.",
            invoice.Id,
            cancellationToken);

        // Get full GST invoice for rendering
        var gstResult = await _mediator.Send(
            new GetGstInvoice_Query { SaleId = command.SaleId },
            cancellationToken);

        if (!gstResult.IsSuccess)
            return Result<PrintInvoice_Response>.Failure(gstResult.Error!);

        return Result<PrintInvoice_Response>.Success(new PrintInvoice_Response
        {
            PrintLogId = log.Id,
            PrintType  = printType,
            Invoice    = gstResult.Data!,
        });
    }
}