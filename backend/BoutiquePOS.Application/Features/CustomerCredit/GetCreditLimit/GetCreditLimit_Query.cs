using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.CustomerCredit.GetCreditLimit;

/// <summary>
/// Returns the customer's current approved credit limit (latest Approved row)
/// and full history of requests. Read-only. See C4 ADR 004 D9.
/// </summary>
public class GetCreditLimit_Query : IRequest<Result<GetCreditLimit_Response>>
{
    public Guid CustomerId { get; set; }
}

public class GetCreditLimit_Response
{
    public Guid CustomerId { get; set; }
    public decimal? CurrentApprovedLimit { get; set; }
    public DateTime? CurrentApprovedAt { get; set; }
    public List<GetCreditLimit_HistoryEntry> History { get; set; } = new();
}

public class GetCreditLimit_HistoryEntry
{
    public Guid Id { get; set; }
    public decimal RequestedAmount { get; set; }
    public decimal? ApprovedAmount { get; set; }
    public string State { get; set; } = string.Empty;
    public DateTime RequestedAt { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public string? RejectionReason { get; set; }
}

public class GetCreditLimit_Handler
    : IRequestHandler<GetCreditLimit_Query, Result<GetCreditLimit_Response>>
{
    private readonly IAppDbContext _db;

    public GetCreditLimit_Handler(IAppDbContext db)
    {
        _db = db;
    }

    public async Task<Result<GetCreditLimit_Response>> Handle(
        GetCreditLimit_Query request, CancellationToken cancellationToken)
    {
        var customerExists = await _db.Customers
            .AnyAsync(c => c.Id == request.CustomerId, cancellationToken);
        if (!customerExists)
            return Result<GetCreditLimit_Response>.Failure("Customer not found.");

        var history = await _db.CreditLimitApprovals
            .Where(a => a.CustomerId == request.CustomerId)
            .OrderByDescending(a => a.RequestedAt)
            .Select(a => new GetCreditLimit_HistoryEntry
            {
                Id = a.Id,
                RequestedAmount = a.RequestedAmount,
                ApprovedAmount = a.ApprovedAmount,
                State = a.State.ToString(),
                RequestedAt = a.RequestedAt,
                ApprovedAt = a.ApprovedAt,
                RejectionReason = a.RejectionReason,
            })
            .ToListAsync(cancellationToken);

        var current = await _db.CreditLimitApprovals
            .Where(a => a.CustomerId == request.CustomerId
                     && a.State == CreditLimitApprovalState.Approved)
            .OrderByDescending(a => a.ApprovedAt)
            .FirstOrDefaultAsync(cancellationToken);

        return Result<GetCreditLimit_Response>.Success(new GetCreditLimit_Response
        {
            CustomerId = request.CustomerId,
            CurrentApprovedLimit = current?.ApprovedAmount,
            CurrentApprovedAt = current?.ApprovedAt,
            History = history,
        });
    }
}