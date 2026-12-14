namespace BoutiquePOS.Domain.Enums;

public enum MovementType
{
    StockEntry,
    Adjustment,
    Sale,
    SaleReturn,
    Exchange,
    GoodsReceipt,

    // C4 Phase C - purchase and disposition movements
    PurchaseReturn,
    DamagedStock,
    WriteOff,
    Reinstatement,

    // C4 P0-5: stock returned to shelf by a posted-sale void.
    SaleVoid
}
