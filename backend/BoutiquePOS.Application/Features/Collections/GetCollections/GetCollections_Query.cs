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
    private readonly ITenantContext? _tenant;
    private readonly ICurrentUserContext? _user;

    public GetCollections_Handler(IAppDbContext db)
    {
        _db = db;
    }

    // W6-0b (GAP-W5-001): with the signed-in user, a user limited to some shops sees only the receipts
    // taken in those shops (a receipt from before shops belongs to the main shop). Owners see every shop.
    public GetCollections_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db;
        _tenant = tenant;
        _user = user;
    }

    public async Task<Result<List<GetCollections_Entry>>> Handle(
        GetCollections_Query request, CancellationToken cancellationToken)
    {
        var customerExists = await _db.Customers
            .AnyAsync(c => c.Id == request.CustomerId, cancellationToken);
        if (!customerExists)
            return Result<List<GetCollections_Entry>>.Failure("Customer not found.");

        var collections = _db.CustomerCollections.Where(c => c.CustomerId == request.CustomerId);
        if (_tenant is not null && _user is not null)
        {
            var scope = await LegacyReportScope.ForAsync(_db, _tenant.TenantId, _user, cancellationToken);
            if (!scope.Everything)
            {
                var shopIds = scope.ShopIds.ToList();
                var unassigned = scope.IncludeUnassigned;
                collections = collections.Where(c => c.ShopId.HasValue ? shopIds.Contains(c.ShopId.Value) : unassigned);
            }
        }

        var rows = await collections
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