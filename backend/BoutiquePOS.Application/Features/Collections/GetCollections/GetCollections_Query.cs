using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Collections.GetCollections;

/// <summary>
/// Returns collection history for a customer, newest first. Read-only.
/// See C4 ADR 004 D7.
/// </summary>
public class GetCollections_Query : IRequest<Result<List<GetCollections_Entry>>>
{
    public Guid CustomerId { get; set; }
}

public class GetCollections_Entry
{
    public Guid CollectionId { get; set; }
    public decimal Amount { get; set; }
    public decimal AppliedAmount { get; set; }
    public decimal UnappliedAmount { get; set; }
    public string PaymentMode { get; set; } = string.Empty;
    public string? ReferenceNumber { get; set; }
    public DateTime CollectedAt { get; set; }
    public DateTime? ReversedAt { get; set; }
}

public class GetCollections_Handler
    : IRequestHandler<GetCollections_Query, Result<List<GetCollections_Entry>>>
{
    private readonly IAppDbContext _db;

    public GetCollections_Handler(IAppDbContext db)
    {
        _db = db;
    }

    public async Task<Result<List<GetCollections_Entry>>> Handle(
        GetCollections_Query request, CancellationToken cancellationToken)
    {
        var customerExists = await _db.Customers
            .AnyAsync(c => c.Id == request.CustomerId, cancellationToken);
        if (!customerExists)
            return Result<List<GetCollections_Entry>>.Failure("Customer not found.");

        var rows = await _db.CustomerCollections
            .Where(c => c.CustomerId == request.CustomerId)
            .OrderByDescending(c => c.CollectedAt)
            .Select(c => new GetCollections_Entry
            {
                CollectionId = c.Id,
                Amount = c.Amount,
                AppliedAmount = c.AppliedAmount,
                UnappliedAmount = c.UnappliedAmount,
                PaymentMode = c.PaymentMode.ToString(),
                ReferenceNumber = c.ReferenceNumber,
                CollectedAt = c.CollectedAt,
                ReversedAt = c.ReversedAt,
            })
            .ToListAsync(cancellationToken);

        return Result<List<GetCollections_Entry>>.Success(rows);
    }
}