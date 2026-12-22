namespace BoutiquePOS.Domain.Enums;

public enum SupplierLedgerMovementType
{
    BillPosted,
    PaymentPosted,
    PaymentAllocated,
    PurchaseReturnCredit,
    Adjustment,
    WriteOff,
    // W3 slice 4: later cash discount on a posted bill, and its reversal.
    CashDiscount,
    CashDiscountReversal,
    // W4 slice 3: a supplier payment reversed (puts the amount back on the bills it paid).
    PaymentReversed
}
