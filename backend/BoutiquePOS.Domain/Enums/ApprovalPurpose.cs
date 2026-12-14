namespace BoutiquePOS.Domain.Enums;

public enum ApprovalPurpose
{
    SaleDiscount,
    BillDiscrepancy,
    PurchaseReturn,
    DamagedStockWriteOff,
    DamagedStockReinstatement,
    Void,
    Reversal,
    Adjustment,
    CreditLimitChange,
    CollectionReversal,
    CreditLimitException,
    ShiftReopen,
    CashVarianceException,
    // C4 P0-5: cashier return above ShopConfiguration.CashierReturnApprovalLimit.
    // Appended (stored as string) - no migration required.
    ReturnLimitException
}