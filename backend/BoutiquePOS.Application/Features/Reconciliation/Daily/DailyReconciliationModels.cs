namespace BoutiquePOS.Application.Features.Reconciliation.Daily;

public class DailyReconciliationLine
{
    public string Name { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Source { get; set; } = string.Empty;
    public string? Notes { get; set; }

    public DailyReconciliationLine() { }

    public DailyReconciliationLine(string name, decimal amount, string source, string? notes = null)
    {
        Name = name;
        Amount = amount;
        Source = source;
        Notes = notes;
    }
}

public class DailyReconciliationReport
{
    public DateOnly BusinessDate { get; set; }
    public Guid StoreId { get; set; }
    public string TimezoneId { get; set; } = string.Empty;
    public TimeSpan CutoffLocal { get; set; }
    public DateTime GeneratedAtUtc { get; set; } = DateTime.UtcNow;

    public List<DailyReconciliationLine> Lines { get; set; } = new();

    // Line helper accessors
    public decimal OpeningFloat => GetLineAmount("OpeningFloat");
    public decimal CashSales => GetLineAmount("CashSales");
    public decimal RefundCash => GetLineAmount("RefundCash");
    public decimal CollectionCash => GetLineAmount("CollectionCash");
    public decimal CollectionNonCash => GetLineAmount("CollectionNonCash");
    public decimal SupplierPaymentCash => GetLineAmount("SupplierPaymentCash");
    public decimal PaidIn => GetLineAmount("PaidIn");
    public decimal PaidOut => GetLineAmount("PaidOut");
    public decimal ExpectedCash => GetLineAmount("ExpectedCash");
    public decimal CountedCash => GetLineAmount("CountedCash");
    public decimal Variance => GetLineAmount("Variance");
    public decimal CreditSalesToday => GetLineAmount("CreditSalesToday");
    public decimal StoreCreditRedeemedToday => GetLineAmount("StoreCreditRedeemedToday");
    public decimal CollectionsOfOldDues => GetLineAmount("CollectionsOfOldDues");
    public decimal ReversalsToday => GetLineAmount("ReversalsToday");
    public decimal ApprovalsConsumedToday => GetLineAmount("ApprovalsConsumedToday");
    public decimal SalesNet => GetLineAmount("SalesNet");
    public decimal SalesTax => GetLineAmount("SalesTax");
    public decimal SalesGross => GetLineAmount("SalesGross");
    public decimal ReturnsNet => GetLineAmount("ReturnsNet");
    public decimal ReturnsTax => GetLineAmount("ReturnsTax");
    public decimal ReturnsGross => GetLineAmount("ReturnsGross");
    public decimal NetRevenue => GetLineAmount("NetRevenue");
    public decimal NetTax => GetLineAmount("NetTax");
    public decimal NetTrade => GetLineAmount("NetTrade");
    public decimal VoidedSalesCount => GetLineAmount("VoidedSalesCount");
    public decimal VoidedSalesGross => GetLineAmount("VoidedSalesGross");

    private decimal GetLineAmount(string name)
        => Lines.FirstOrDefault(l => l.Name == name)?.Amount ?? 0m;
}
