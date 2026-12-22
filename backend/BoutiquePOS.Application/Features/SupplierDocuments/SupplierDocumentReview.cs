using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Documents;
using BoutiquePOS.Application.Common.Purchasing;
using BoutiquePOS.Domain.Entities.Documents;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.SupplierDocuments;

// W3 slice 8 (UX-04; DOC-12, DOC-13, DOC-18; check W3-04): the invoice review workspace. For the SAVED
// draft version it shows, from the server:
//   - each line: bill text, our item (or "not matched"), paid and free quantity, stock now and after posting;
//   - possible items for a line that is not matched (never chosen by the system; a person picks one);
//   - the bill total worked out by the server, the total printed on the bill and the difference;
//   - a costing preview with the company's costing rules (the same calculation as posting). Nothing is
//     saved: the costing is frozen only when the bill is posted, through the normal posting.
// Reading this changes nothing.
public class ReviewLine
{
    public int Index { get; set; }
    public string? SupplierItemText { get; set; }
    public Guid? ProductVariantId { get; set; }
    public string? ProductLabel { get; set; }
    public string Match { get; set; } = "NotMatched";   // Matched | NotMatched | ToCheck
    public int PaidQuantity { get; set; }
    public int FreeQuantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal LineDiscountAmount { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal LineTotal { get; set; }               // value - line discount + tax
    public decimal? StockNow { get; set; }               // whole business, base units
    public decimal? StockAfterPosting { get; set; }
    public List<ItemSuggestion> Suggestions { get; set; } = new();
    // Costing preview (null when a costing rule is not set)
    public decimal? AllocatedBillDiscount { get; set; }
    public decimal? AllocatedCharges { get; set; }
    public decimal? IncludedTax { get; set; }
    public decimal? AllocatedRemainder { get; set; }
    public decimal? LandedValue { get; set; }
    public decimal? LandedUnitCost { get; set; }
}

public class ItemSuggestion
{
    public Guid ProductVariantId { get; set; }
    public string Label { get; set; } = string.Empty;
}

public class SupplierDocumentReview
{
    public Guid DocumentId { get; set; }
    public int DraftVersion { get; set; }
    public string Status { get; set; } = string.Empty;
    public List<ReviewLine> Lines { get; set; } = new();
    public int MatchedLines { get; set; }
    public int NotMatchedLines { get; set; }
    public int ValuesToCheck { get; set; }
    public decimal LinesTotal { get; set; }
    public decimal BillDiscountAmount { get; set; }
    public decimal Charges { get; set; }                 // freight + other charges
    public decimal RoundingAmount { get; set; }
    public decimal ServerTotal { get; set; }
    public decimal? PrintedTotal { get; set; }
    public decimal? Difference { get; set; }             // printed - server
    public string CostingPolicy { get; set; } = string.Empty;
    public string CostingStatus { get; set; } = string.Empty;
    public decimal? AllocationRemainder { get; set; }
    public bool CostingIsPreview { get; set; } = true;
    public List<string> Problems { get; set; } = new();
}

public class GetSupplierDocumentReview_Query : IRequest<Result<SupplierDocumentReview>>
{
    public Guid DocumentId { get; set; }
}

public class GetSupplierDocumentReview_Handler : IRequestHandler<GetSupplierDocumentReview_Query, Result<SupplierDocumentReview>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    public GetSupplierDocumentReview_Handler(IAppDbContext db, ITenantContext tenant) { _db = db; _tenant = tenant; }

    /// <summary>Words of the bill text (3+ letters or digits) used to look for possible items.</summary>
    public static List<string> SearchWords(string? text) =>
        DocumentReading.NormaliseItemText(text).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => new string(w.Where(char.IsLetterOrDigit).ToArray()))
            .Where(w => w.Length >= 3).Distinct().Take(4).ToList();

    public async Task<Result<SupplierDocumentReview>> Handle(GetSupplierDocumentReview_Query q, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var doc = await _db.SupplierDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.TenantId == tenantId && d.Id == q.DocumentId, ct);
        if (doc is null) return Result<SupplierDocumentReview>.Failure("Document not found.", SupplierDocumentErrors.NotFound);
        var draft = SupplierDocumentRules.ReadDraft(doc.DraftJson);
        var uncertain = new HashSet<string>(draft.UncertainFields);

        var review = new SupplierDocumentReview
        {
            DocumentId = doc.Id, DraftVersion = doc.DraftVersion, Status = doc.Status.ToString(),
            BillDiscountAmount = draft.BillDiscountAmount, Charges = draft.FreightAmount + draft.OtherChargesAmount,
            RoundingAmount = draft.RoundingAmount, PrintedTotal = draft.PrintedTotal,
        };

        var variantIds = draft.Lines.Where(l => l.ProductVariantId.HasValue).Select(l => l.ProductVariantId!.Value).Distinct().ToList();
        var labels = await _db.ProductVariants.AsNoTracking().Where(v => v.TenantId == tenantId && variantIds.Contains(v.Id))
            .Select(v => new { v.Id, Label = v.Product.Name + " — " + v.Sku }).ToDictionaryAsync(v => v.Id, v => v.Label, ct);
        var stock = await _db.InventoryStocks.AsNoTracking().Where(s => s.TenantId == tenantId && variantIds.Contains(s.ProductVariantId))
            .GroupBy(s => s.ProductVariantId).Select(g => new { Id = g.Key, Qty = g.Sum(s => s.QuantityOnHand) })
            .ToDictionaryAsync(s => s.Id, s => s.Qty, ct);

        for (var i = 0; i < draft.Lines.Count; i++)
        {
            var l = draft.Lines[i];
            var value = Math.Round(l.Quantity * l.UnitCost, 2, MidpointRounding.AwayFromZero);
            var toCheck = uncertain.Any(f => f == $"lines[{i}]" || f.StartsWith($"lines[{i}]."));
            var line = new ReviewLine
            {
                Index = i, SupplierItemText = l.SupplierItemText, ProductVariantId = l.ProductVariantId,
                ProductLabel = l.ProductVariantId is Guid v && labels.TryGetValue(v, out var label) ? label : l.ProductLabel,
                Match = l.ProductVariantId is null ? "NotMatched" : toCheck ? "ToCheck" : "Matched",
                PaidQuantity = l.Quantity, FreeQuantity = l.FreeQuantity, UnitCost = l.UnitCost, LineDiscountAmount = l.LineDiscountAmount,
                TaxAmount = l.TaxAmount, LineTotal = value - l.LineDiscountAmount + l.TaxAmount,
            };
            if (l.ProductVariantId is Guid id)
            {
                var now = stock.TryGetValue(id, out var qty) ? qty : 0m;
                line.StockNow = now;
                line.StockAfterPosting = now + l.Quantity + l.FreeQuantity;
            }
            else
            {
                // Possible items for a person to choose from: active items whose name or SKU contains a word of the bill text.
                var words = SearchWords(l.SupplierItemText);
                if (words.Count > 0)
                {
                    var candidates = _db.ProductVariants.AsNoTracking().Where(v => v.TenantId == tenantId && v.IsActive);
                    var found = new List<ItemSuggestion>();
                    foreach (var word in words)
                    {
                        var lower = word.ToLowerInvariant();
                        found.AddRange(await candidates
                            .Where(v => v.Product.Name.ToLower().Contains(lower) || v.Sku.ToLower().Contains(lower))
                            .OrderBy(v => v.Product.Name).ThenBy(v => v.Sku).Take(5)
                            .Select(v => new ItemSuggestion { ProductVariantId = v.Id, Label = v.Product.Name + " — " + v.Sku })
                            .ToListAsync(ct));
                    }
                    // Items matching more words first.
                    line.Suggestions = found.GroupBy(f => f.ProductVariantId).OrderByDescending(g => g.Count()).ThenBy(g => g.First().Label)
                        .Select(g => g.First()).Take(5).ToList();
                }
            }
            review.Lines.Add(line);
        }

        review.MatchedLines = review.Lines.Count(l => l.Match == "Matched");
        review.NotMatchedLines = review.Lines.Count(l => l.Match == "NotMatched");
        review.ValuesToCheck = draft.UncertainFields.Count;
        review.LinesTotal = review.Lines.Sum(l => l.LineTotal);
        review.ServerTotal = SupplierDocumentRules.DraftTotal(draft);
        if (draft.PrintedTotal is decimal printed) review.Difference = printed - review.ServerTotal;

        // Costing preview: the same calculation as posting, on objects that are never saved.
        var policy = await PurchaseCostingPolicy.ReadAsync(_db, tenantId, ct);
        var bill = new SupplierBill
        {
            TenantId = tenantId, BillDiscountAmount = draft.BillDiscountAmount, FreightAmount = draft.FreightAmount,
            OtherChargesAmount = draft.OtherChargesAmount, RoundingAmount = draft.RoundingAmount,
        };
        var billLines = draft.Lines.Select((l, i) => new SupplierBillLineItem
        {
            TenantId = tenantId, LineNumber = i + 1, ProductVariantId = l.ProductVariantId ?? Guid.Empty,
            BilledQuantity = l.Quantity, BilledUnitCost = l.UnitCost, FreeQuantity = l.FreeQuantity,
            LineSubTotal = Math.Round(l.Quantity * l.UnitCost, 2, MidpointRounding.AwayFromZero),
            LineDiscountAmount = l.LineDiscountAmount, LineTaxAmount = l.TaxAmount,
        }).ToList();
        PurchaseCosting.Allocate(bill, billLines, policy);
        review.CostingPolicy = bill.CostingPolicy ?? string.Empty;
        review.CostingStatus = "Preview (not saved): " + bill.CostingStatus;
        review.AllocationRemainder = bill.AllocationRemainder;
        for (var i = 0; i < billLines.Count; i++)
        {
            var b = billLines[i];
            var r = review.Lines[i];
            r.AllocatedBillDiscount = b.AllocatedBillDiscount;
            r.AllocatedCharges = b.AllocatedCharges;
            r.IncludedTax = b.IncludedTax;
            r.AllocatedRemainder = b.AllocatedRemainder;
            r.LandedValue = b.LandedValue;
            r.LandedUnitCost = b.LandedUnitCost;
        }
        if (doc.Status == SupplierDocumentStatus.Posted)
        {
            review.CostingIsPreview = false;
            review.CostingStatus = "Posted: see the bill's frozen costing (the preview is not shown for posted documents).";
            foreach (var r in review.Lines)
            {
                r.AllocatedBillDiscount = r.AllocatedCharges = r.IncludedTax = r.AllocatedRemainder = r.LandedValue = r.LandedUnitCost = null;
                r.StockAfterPosting = null;
            }
        }
        else
        {
            review.Problems = await SupplierDocumentRules.ProblemsAsync(_db, tenantId, draft, ct);
        }
        return Result<SupplierDocumentReview>.Success(review);
    }
}
