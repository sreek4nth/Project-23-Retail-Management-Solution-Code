using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace BoutiquePOS.Application.Features.Billing.CompleteSale;

public class GetSaleByOperationKey_Query : IRequest<Result<JsonElement?>>
{
    public string OperationKey { get; set; } = string.Empty;
}

public class GetSaleByOperationKey_Handler : IRequestHandler<GetSaleByOperationKey_Query, Result<JsonElement?>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserContext _user;

    public GetSaleByOperationKey_Handler(IAppDbContext context, ITenantContext tenantContext, ICurrentUserContext user)
    {
        _context = context;
        _tenantContext = tenantContext;
        _user = user;
    }

    public async Task<Result<JsonElement?>> Handle(GetSaleByOperationKey_Query request, CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;
        var key = (request.OperationKey ?? string.Empty).Trim();

        if (string.IsNullOrEmpty(key))
            return Result<JsonElement?>.Failure("Operation key is required.", "operation_key_required");

        var row = await _context.PostedOperations
            .AsNoTracking()
            .Where(o => o.TenantId == tenantId && o.OperationKey == key)
            .Select(o => new { o.ResponseJson })
            .FirstOrDefaultAsync(cancellationToken);

        if (row == null)
            return Result<JsonElement?>.Success(null);

        if (string.IsNullOrWhiteSpace(row.ResponseJson))
            return Result<JsonElement?>.Failure("Previous checkout outcome unknown; retry is blocked until resolved.", "operation_key_pending");

        using var doc = JsonDocument.Parse(row.ResponseJson);

        // W5.1-0a (GAP-W5-001): the stored result is a bill; only a user who may see the bill's shop gets it.
        Guid? saleId = null;
        foreach (var p in doc.RootElement.EnumerateObject())
            if (string.Equals(p.Name, "SaleId", StringComparison.OrdinalIgnoreCase) && p.Value.TryGetGuid(out var g))
                saleId = g;
        if (saleId is Guid sid)
        {
            var shopId = await _context.Sales.AsNoTracking()
                .Where(s => s.TenantId == tenantId && s.Id == sid)
                .Select(s => s.ShopId)
                .FirstOrDefaultAsync(cancellationToken);
            if (!await BoutiquePOS.Application.Features.Organization.ShopScopeService.CanViewRecordAsync(
                    _context, tenantId, _user.UserId, _user.Role, shopId, cancellationToken))
                return Result<JsonElement?>.Failure("This bill belongs to a shop you cannot see.", LegacyReportScope.OutsideYourShops);
        }

        return Result<JsonElement?>.Success(doc.RootElement.Clone());
    }
}