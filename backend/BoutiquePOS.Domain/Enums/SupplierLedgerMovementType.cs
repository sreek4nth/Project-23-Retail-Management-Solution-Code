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
    CashDiscountReversal
}
