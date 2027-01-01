using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Domain.Interfaces;
using MediatR;

namespace BoutiquePOS.Application.Features.Billing.NextInvoiceNumber;

/// <summary>
/// ENH-16 / REQ-08: the counter shows the number the next saved bill would get. Read only: nothing is reserved,
/// so an unsaved or cancelled bill leaves no gap in the GST invoice series. The bill gets its real number at save.
/// </summary>
public class GetNextInvoiceNumber_Query : IRequest<Result<GetNextInvoiceNumber_Response>>
{
}

public class GetNextInvoiceNumber_Response
{
    public string NextInvoiceNumber { get; set; } = string.Empty;
    public DateTime AsOfUtc { get; set; }
    public bool IsExpected { get; set; } = true;   // always an expectation, never a reservation
}

public class GetNextInvoiceNumber_Handler : IRequestHandler<GetNextInvoiceNumber_Query, Result<GetNextInvoiceNumber_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;

    public GetNextInvoiceNumber_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    public async Task<Result<GetNextInvoiceNumber_Response>> Handle(GetNextInvoiceNumber_Query request, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var next = await InvoiceNumberGenerator.PeekNextInvoiceNumberAsync(_db, _tenant.TenantId, now, cancellationToken);
        return Result<GetNextInvoiceNumber_Response>.Success(new GetNextInvoiceNumber_Response { NextInvoiceNumber = next, AsOfUtc = now });
    }
}
