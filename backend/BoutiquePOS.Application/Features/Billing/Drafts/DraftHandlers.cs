using BoutiquePOS.Application.Common;
using System.Text.Json;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Billing.Drafts;

public class SaveDraft_Command : IRequest<Result<Guid>>
{
    public Guid? DraftId { get; set; }
    public Guid? CustomerId { get; set; }
    public string PayloadJson { get; set; } = string.Empty;
    public string? ReferenceNote { get; set; }

    // C2 (Item 1): optimistic concurrency. If the caller saw revision N and the DB
    // is now at N+1, the save is rejected instead of silently overwriting.
    public int? ExpectedRevision { get; set; }
}

public class SaveDraft_Handler : IRequestHandler<SaveDraft_Command, Result<Guid>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserContext _currentUserContext;

    public SaveDraft_Handler(IAppDbContext context, ITenantContext tenantContext, ICurrentUserContext currentUserContext)
    {
        _context = context;
        _tenantContext = tenantContext;
        _currentUserContext = currentUserContext;
    }

    public async Task<Result<Guid>> Handle(SaveDraft_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;
        var userId = _currentUserContext.UserId;

        SaleDraft draft;
        if (request.DraftId.HasValue)
        {
            draft = await _context.SaleDrafts
                .FirstOrDefaultAsync(d => d.Id == request.DraftId.Value && d.TenantId == tenantId, cancellationToken);

            if (draft == null) return Result<Guid>.Failure("Draft not found.");
            if (draft.CashierUserId != userId) return Result<Guid>.Failure("Unauthorized to edit this draft.");
            if (draft.SaleId != null) return Result<Guid>.Failure("This draft has already been posted and cannot be modified.");

            // C2 (Item 1): reject stale writes. Missing ExpectedRevision = caller
            // does not care (used by the initial POST that creates the draft).
            // When provided, it must match the DB revision exactly.
            if (request.ExpectedRevision.HasValue && draft.Revision != request.ExpectedRevision.Value)
            {
                return Result<Guid>.Failure(
                    $"Draft has changed on the server since you opened it (server revision {draft.Revision}). Please reload the draft and try again.");
            }
        }
        else
        {
            draft = new SaleDraft
            {
                TenantId = tenantId,
                CashierUserId = userId,
                CreatedAt = DateTime.UtcNow,
                Revision = 1
            };
            _context.SaleDrafts.Add(draft);
        }

        if (request.DraftId.HasValue)
        {
            draft.Revision += 1;
        }

        draft.CustomerId = request.CustomerId;
        draft.DraftPayloadJson = request.PayloadJson;
        draft.ReferenceNote = request.ReferenceNote;
        draft.LastModifiedAt = DateTime.UtcNow;
        draft.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync(cancellationToken);
        return Result<Guid>.Success(draft.Id);
    }
}

public class GetDraft_Query : IRequest<Result<SaleDraft>>
{
    public Guid DraftId { get; set; }
}

public class GetDraft_Handler : IRequestHandler<GetDraft_Query, Result<SaleDraft>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserContext _currentUserContext;

    public GetDraft_Handler(IAppDbContext context, ITenantContext tenantContext, ICurrentUserContext currentUserContext)
    {
        _context = context;
        _tenantContext = tenantContext;
        _currentUserContext = currentUserContext;
    }

    public async Task<Result<SaleDraft>> Handle(GetDraft_Query request, CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;
        var userId = _currentUserContext.UserId;

        var draft = await _context.SaleDrafts
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == request.DraftId && d.TenantId == tenantId, cancellationToken);

        if (draft == null) return Result<SaleDraft>.Failure("Draft not found.");
        if (draft.CashierUserId != userId) return Result<SaleDraft>.Failure("Unauthorized to view this draft.");

        return Result<SaleDraft>.Success(draft);
    }
}

public class MarkDraftPosted_Command : IRequest<Result<bool>>
{
    public Guid DraftId { get; set; }
    public Guid SaleId { get; set; }
}

public class MarkDraftPosted_Handler : IRequestHandler<MarkDraftPosted_Command, Result<bool>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserContext _currentUserContext;

    public MarkDraftPosted_Handler(IAppDbContext context, ITenantContext tenantContext, ICurrentUserContext currentUserContext)
    {
        _context = context;
        _tenantContext = tenantContext;
        _currentUserContext = currentUserContext;
    }

    public async Task<Result<bool>> Handle(MarkDraftPosted_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;
        var userId = _currentUserContext.UserId;

        var draft = await _context.SaleDrafts
            .FirstOrDefaultAsync(d => d.Id == request.DraftId && d.TenantId == tenantId, cancellationToken);

        if (draft == null) return Result<bool>.Failure("Draft not found.");
        if (draft.CashierUserId != userId) return Result<bool>.Failure("Unauthorized.");
        if (draft.SaleId != null) return Result<bool>.Failure("Draft already posted.");

        // C2 Correction C: verify sale exists for tenant + cashier.
        var sale = await _context.Sales
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == request.SaleId
                                   && s.TenantId == tenantId
                                   && s.CashierUserId == userId,
                                 cancellationToken);

        if (sale == null)
            return Result<bool>.Failure("Sale ID is not valid for this cashier and tenant.");

        draft.SaleId = request.SaleId;
        draft.PostedAt = DateTime.UtcNow;
        draft.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync(cancellationToken);
        return Result<bool>.Success(true);
    }
}

public class ValidateDraft_Query : IRequest<Result<DraftValidationResult>>
{
    public Guid DraftId { get; set; }
}

public class DraftValidationResult
{
    public bool IsValid { get; set; }
    public List<string> Warnings { get; set; } = new();
}

public class ValidateDraft_Handler : IRequestHandler<ValidateDraft_Query, Result<DraftValidationResult>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserContext _currentUserContext;

    public ValidateDraft_Handler(IAppDbContext context, ITenantContext tenantContext, ICurrentUserContext currentUserContext)
    {
        _context = context;
        _tenantContext = tenantContext;
        _currentUserContext = currentUserContext;
    }

    public async Task<Result<DraftValidationResult>> Handle(ValidateDraft_Query request, CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;
        var userId = _currentUserContext.UserId;

        var draft = await _context.SaleDrafts
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == request.DraftId && d.TenantId == tenantId, cancellationToken);

        if (draft == null) return Result<DraftValidationResult>.Failure("Draft not found.");
        if (draft.CashierUserId != userId) return Result<DraftValidationResult>.Failure("Unauthorized.");

        var result = new DraftValidationResult { IsValid = true };

        // C2 (Item 1): a posted draft can never be resumed.
        if (draft.SaleId != null)
        {
            result.IsValid = false;
            result.Warnings.Add("This draft has already been posted as a sale and cannot be resumed.");
            return Result<DraftValidationResult>.Success(result);
        }

        // C2 (Item 1): parse the draft payload and compare against current
        // catalogue + inventory state so the cashier is warned before posting
        // a stale bill.
        try
        {
            using var doc = JsonDocument.Parse(draft.DraftPayloadJson);
            if (doc.RootElement.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in items.EnumerateArray())
                {
                    if (!item.TryGetProperty("productVariantId", out var vidProp) ||
                        !Guid.TryParse(vidProp.GetString(), out var variantId))
                    {
                        continue;
                    }

                    var variant = await _context.ProductVariants
                        .AsNoTracking()
                        .Include(v => v.Product)
                        .Include(v => v.InventoryStock)
                        .FirstOrDefaultAsync(v => v.Id == variantId && v.TenantId == tenantId, cancellationToken);

                    var displayName = item.TryGetProperty("productName", out var nameProp)
                        ? nameProp.GetString() ?? variantId.ToString()
                        : variantId.ToString();

                    if (variant == null)
                    {
                        result.IsValid = false;
                        result.Warnings.Add($"Item '{displayName}' no longer exists. Please remove it from the draft.");
                        continue;
                    }

                    var currentPrice = variant.SellingPrice;
                    var currentTaxRate = variant.Product.GstRate;
                    var currentStock = variant.InventoryStock?.QuantityOnHand ?? 0;

                    var draftPrice = item.TryGetProperty("sellingPrice", out var p) && p.ValueKind == JsonValueKind.Number
                        ? p.GetDecimal() : (decimal?)null;
                    var draftTaxRate = item.TryGetProperty("gstRate", out var t) && t.ValueKind == JsonValueKind.Number
                        ? t.GetDecimal() : (decimal?)null;
                    var draftQty = item.TryGetProperty("quantity", out var q) && q.ValueKind == JsonValueKind.Number
                        ? q.GetDecimal() : 1m;

                    // W1 slice 7c: a line billed at a selling rate is checked against that rate's price now.
                    var draftRateSlot = item.TryGetProperty("rateSlot", out var rs) && rs.ValueKind == JsonValueKind.Number
                        ? rs.GetInt32() : (int?)null;
                    if (draftRateSlot.HasValue)
                    {
                        var slot = draftRateSlot.Value;
                        var ratePrice = await _context.VariantRates.AsNoTracking()
                            .Where(r => r.ProductVariantId == variantId && r.TenantId == tenantId && r.Slot == slot)
                            .Select(r => (decimal?)r.Price)
                            .FirstOrDefaultAsync(cancellationToken);
                        var draftRatePrice = item.TryGetProperty("rateUnitPrice", out var rp) && rp.ValueKind == JsonValueKind.Number
                            ? rp.GetDecimal() : (decimal?)null;
                        if (ratePrice is null or <= 0m)
                        {
                            result.IsValid = false;
                            result.Warnings.Add($"{displayName}: the selling rate chosen for this line is no longer set.");
                        }
                        else if (draftRatePrice.HasValue && Math.Abs(draftRatePrice.Value - ratePrice.Value) > 0.01m)
                        {
                            result.IsValid = false;
                            result.Warnings.Add($"{displayName}: rate changed from {draftRatePrice.Value:0.00} to {ratePrice.Value:0.00}.");
                        }
                    }
                    else if (draftPrice.HasValue && Math.Abs(draftPrice.Value - currentPrice) > 0.01m)
                    {
                        result.IsValid = false;
                        result.Warnings.Add($"{displayName}: price changed from {draftPrice.Value:0.00} to {currentPrice:0.00}.");
                    }

                    if (draftTaxRate.HasValue && Math.Abs(draftTaxRate.Value - currentTaxRate) > 0.001m)
                    {
                        result.IsValid = false;
                        result.Warnings.Add($"{displayName}: GST rate changed from {draftTaxRate.Value}% to {currentTaxRate}%.");
                    }

                    if (draftQty > currentStock)
                    {
                        result.IsValid = false;
                        result.Warnings.Add($"{displayName}: only {currentStock} in stock (draft had {draftQty}).");
                    }
                }
            }
        }
        catch (JsonException)
        {
            result.IsValid = false;
            result.Warnings.Add("Draft payload is corrupted and cannot be safely resumed. Please discard and re-enter the bill.");
        }

        return Result<DraftValidationResult>.Success(result);
    }
}
