using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.CustomerOpeningBalance;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Collections.GetOpenDues;

/// <summary>
/// W4 slice 2 (NR-16; UX-05): the customer's dues that are still open, oldest first, with the shop and
/// legal entity whose books they are in, so a receipt can be put against chosen dues. Open = the due less
/// the money already put against it (reversed allocations do not count). A collection reversal row is
/// not a due (G-20); a reversed opening due is no longer owed. Read-only.
/// </summary>
public class GetOpenDues_Query : IRequest<Result<List<OpenDue>>>
{
    public Guid CustomerId { get; set; }
}

public class OpenDue
{
    public Guid CustomerLedgerId { get; set; }
    public string Kind { get; set; } = string.Empty;          // Sale / OpeningBalance / other
    public string Reference { get; set; } = string.Empty;     // invoice number, or "Opening due"
    public DateTime PostedAt { get; set; }
    public decimal Amount { get; set; }
    public decimal Open { get; set; }
    public Guid? ShopId { get; set; }
    public Guid? LegalEntityId { get; set; }
    public string? EntityName { get; set; }
    public int AgeDays { get; set; }
}

public class GetOpenDues_Handler : IRequestHandler<GetOpenDues_Query, Result<List<OpenDue>>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;

    private readonly ICurrentUserContext? _user;
    public GetOpenDues_Handler(IAppDbContext db, ITenantContext tenant) { _db = db; _tenant = tenant; }

    // W6-0b (GAP-W5-001): a receipt pays the dues of its shop's legal entity (W4), so a user limited to
    // some shops sees the open dues of those shops' entities only (dues from before shops: main shop rule).
    public GetOpenDues_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user) { _db = db; _tenant = tenant; _user = user; }

    public async Task<Result<List<OpenDue>>> Handle(GetOpenDues_Query q, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        if (!await _db.Customers.AnyAsync(c => c.Id == q.CustomerId && c.TenantId == tenantId, ct))
            return Result<List<OpenDue>>.Failure("Customer not found.");

        var charges = await _db.CustomerLedgers.AsNoTracking()
            .Where(l => l.TenantId == tenantId && l.CustomerId == q.CustomerId && l.State == CustomerLedgerState.Posted
                        && l.AmountDelta > 0m && l.ReferenceType != "CollectionReversal")
            .OrderBy(l => l.PostedAt).ThenBy(l => l.Id)
            .ToListAsync(ct);
        var reversedOpenings = await _db.CustomerLedgers.AsNoTracking()
            .Where(l => l.TenantId == tenantId && l.CustomerId == q.CustomerId && l.ReferenceType == OpeningBalanceRefs.Reversal && l.ReferenceId != null)
            .Select(l => l.ReferenceId!.Value).ToListAsync(ct);
        charges = charges.Where(c => !(c.ReferenceType == OpeningBalanceRefs.Opening && reversedOpenings.Contains(c.Id))).ToList();
        if (_user is not null)
        {
            var scope = await LegacyReportScope.ForAsync(_db, tenantId, _user, ct);
            if (!scope.Everything)
            {
                var shopIds = scope.ShopIds.ToList();
                var entityIds = (await _db.Shops.AsNoTracking()
                        .Where(s => s.TenantId == tenantId && shopIds.Contains(s.Id)).Select(s => s.LegalEntityId).ToListAsync(ct))
                    .ToHashSet();
                charges = charges.Where(c => c.LegalEntityId is Guid e ? entityIds.Contains(e) : scope.IncludeUnassigned).ToList();
            }
        }

        var ids = charges.Select(c => c.Id).ToList();
        var applied = (await _db.CustomerCollectionAllocations.AsNoTracking()
                .Where(a => a.TenantId == tenantId && a.ReversedAt == null && ids.Contains(a.CustomerLedgerId))
                .Select(a => new { a.CustomerLedgerId, a.AppliedAmount }).ToListAsync(ct))
            .GroupBy(a => a.CustomerLedgerId).ToDictionary(g => g.Key, g => g.Sum(x => x.AppliedAmount));
        // W5.1-0c (F-47): dues lowered by returns of goods from a bill are not open.
        await BoutiquePOS.Application.Features.Returns.Common.CreditReturnRule.AddLoweredToAppliedAsync(
            _db, tenantId, charges.Select(c => (c.Id, c.ReferenceType, c.ReferenceId, c.AmountDelta)), applied, ct);
        var saleIds = charges.Where(c => c.ReferenceType == "Sale" && c.ReferenceId != null).Select(c => c.ReferenceId!.Value).ToList();
        var invoices = await _db.Invoices.AsNoTracking().Where(i => i.TenantId == tenantId && saleIds.Contains(i.SaleId))
            .ToDictionaryAsync(i => i.SaleId, i => i.InvoiceNumber, ct);
        var entities = await _db.LegalEntities.AsNoTracking().Where(e => e.TenantId == tenantId).ToDictionaryAsync(e => e.Id, e => e.Name, ct);

        var now = DateTime.UtcNow;
        var list = new List<OpenDue>();
        foreach (var c in charges)
        {
            var open = c.AmountDelta - (applied.TryGetValue(c.Id, out var a) ? a : 0m);
            if (open <= 0m) continue;
            list.Add(new OpenDue
            {
                CustomerLedgerId = c.Id,
                Kind = c.ReferenceType,
                Reference = c.ReferenceType == "Sale" && c.ReferenceId is Guid sid && invoices.TryGetValue(sid, out var inv) ? inv
                    : c.ReferenceType == OpeningBalanceRefs.Opening ? "Opening due" : c.ReferenceType,
                PostedAt = c.PostedAt,
                Amount = c.AmountDelta,
                Open = open,
                ShopId = c.ShopId,
                LegalEntityId = c.LegalEntityId,
                EntityName = c.LegalEntityId is Guid eid && entities.TryGetValue(eid, out var n) ? n : null,
                AgeDays = Math.Max(0, (int)(now - c.PostedAt).TotalDays),
            });
        }
        return Result<List<OpenDue>>.Success(list);
    }
}
