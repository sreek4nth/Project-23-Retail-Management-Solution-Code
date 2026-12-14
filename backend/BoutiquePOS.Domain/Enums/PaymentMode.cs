namespace BoutiquePOS.Domain.Enums;

public enum PaymentMode
{
    Cash,
    UPI,
    Card,

    // Phase 5 — Returns
    StoreCredit,

    // C4 ADR 007 — Exchange = Return + new sale. Tenders the replacement sale
    // with the returned value and settles the matching refund reservations.
    // Excluded from cash lines in reports; shown as a non-cash tender.
    ExchangeCredit
}