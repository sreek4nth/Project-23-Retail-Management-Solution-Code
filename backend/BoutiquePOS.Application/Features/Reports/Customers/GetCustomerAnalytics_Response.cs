// BoutiquePOS.Application/Features/Reports/Customers/GetCustomerAnalytics_Response.cs
// Phase 6 — Customer ranking and repeat purchase visibility.

namespace BoutiquePOS.Application.Features.Reports.Customers;

public class CustomerAnalyticsResponse
{
    public DateOnly FromDate { get; init; }
    public DateOnly ToDate   { get; init; }

    public int TotalCustomersWithPurchases { get; init; }
    public int RepeatCustomerCount         { get; init; }   // invoiceCount >= 2 in period

    public IReadOnlyList<CustomerAnalyticsItem> TopCustomers { get; init; }
        = Array.Empty<CustomerAnalyticsItem>();

    public IReadOnlyList<CustomerAnalyticsItem> RepeatCustomers { get; init; }
        = Array.Empty<CustomerAnalyticsItem>();
}

public class CustomerAnalyticsItem
{
    public string   CustomerId          { get; init; } = string.Empty;
    public string   CustomerName        { get; init; } = string.Empty;
    public string   MobileNumber        { get; init; } = string.Empty;
    public int      InvoiceCount        { get; init; }
    public decimal  TotalSpend          { get; init; }
    public decimal  AverageInvoiceValue { get; init; }
    public DateOnly LastPurchaseDate    { get; init; }
    public bool     IsRepeat            { get; init; }   // invoiceCount >= 2
}