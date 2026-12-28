namespace BoutiquePOS.Domain.Enums;

public enum AuditAction
{
    // Phase 7 ? GST & Tax
    GstConfigurationCreated = 1,
    GstConfigurationUpdated = 2,
    HsnCodeCreated          = 3,
    HsnCodeUpdated          = 4,
    ProductTaxMappingSet    = 5,

    // Phase 3 ? Billing
    InvoiceGenerated        = 10,
    InvoicePrinted          = 11,
    InvoiceReprinted        = 12,

    // Phase 2 ? Inventory
    StockEntryAdded         = 20,
    StockAdjusted           = 21,

    // Phase 5 ? Returns
    SaleReturn              = 30,
    ExchangeProcessed       = 31,
    RefundRecorded          = 32,

    // Phase 0 ? Auth
    UserLoggedIn            = 40,
    UserRegistered          = 41,

    // Phase 8 ? Supplier Management
    SupplierCreated         = 50,
    SupplierUpdated         = 51,
    SupplierDeactivated     = 52,

    // Phase 9 ? Purchase Orders
    PurchaseOrderCreated    = 60,
    PurchaseOrderUpdated    = 61,
    PurchaseOrderSubmitted  = 62,
    PurchaseOrderApproved   = 63,
    PurchaseOrderCancelled  = 64,
    PurchaseOrderClosed     = 65,
    GoodsReceiptPosted      = 66,

    // C4 Phase D - Customer Credit
    CreditLimitRequested    = 70,
    CreditLimitApproved     = 71,
    CreditLimitRejected     = 72,
    CreditLimitExpired      = 73,

    // C4 Phase D - Collections
    CollectionRecorded      = 74,
    CollectionReversed      = 75,

    // C4 Phase E - Shop Configuration
    ShopConfigurationCreated = 80,
    ShopConfigurationUpdated = 81,

    // C4 Phase E - Shifts
    ShiftOpened = 90,
    CashMovementRecorded = 91,
    ShiftClosed = 92,
    ShiftReopened = 93,

    // C4 P0-5 - price override (DEC-06 #2)
    SalePriceOverridden = 100,

    // C4 P0-5 - posted-sale void (DEC-06 #7)
    SaleVoided = 101,

    // C4 P0-C - manager resolution of an Unknown refund reservation
    RefundReservationResolved = 102,

    // C4 final run, G-01 - customer opening due (stored as int; appended, no migration)
    CustomerOpeningBalancePosted   = 103,
    CustomerOpeningBalanceReversed = 104,

    // C4 final run, G-04 - purchase return posted with manager approval
    PurchaseReturnPosted = 105,
    // W1 NR-02 - per-shop access grants (stored as int; appended, no migration)
    ShopAccessGranted = 110,
    ShopAccessRevoked = 111,
    
    // W1 NR-22 - versioned configuration change (before/after, secrets redacted)
    ConfigurationChanged = 112,

    // W1 slice 8a (CTL-15/OPS-14) - login events (stored as int; appended, no migration).
    // A successful login uses the existing UserLoggedIn (40).
    LoginFailed        = 113, // wrong password, or unknown/inactive account
    LoginRefusedLocked = 114, // the account was already locked
    AccountLocked      = 115, // too many wrong passwords: the account is now locked

    // W1 slice 8b (ADM-20/OPS-21/OPS-22) - time-limited support access.
    SupportAccountChanged  = 116, // a staff account was marked or unmarked as a support account
    SupportAccessGranted   = 117,
    SupportAccessRevoked   = 118,
    SupportAccessRefused   = 119, // a support account tried to log in with no open grant

    // W4 slice 4 (NR-18) - expenses and DayBook closes (stored as int; appended, no migration).
    ExpenseRecorded = 120,
    DayBookClosed   = 121,
    TenderChecked   = 122,   // W4 slice 5: a UPI/card payment marked Matched or Exception
    DeliveryTaskChanged = 123, // W4 slice 6: cross-shop delivery created, failed, delivered or cancelled
    UpiQrChanged = 124,        // W5 slice 0: a shop's static UPI QR picture uploaded or removed (owner)
    PainterChanged = 125,      // W5 slice 1: painter added or changed
    CommissionRuleSet = 126,   // W5 slice 1: a new commission rule version (owner)
    PainterLinked = 127,       // W5 slice 1: a bill linked to a painter
    CommissionPaid = 128,      // W5 slice 1: a manual commission payout
    PrintTested = 129,         // W5 slice 3: a test print (no invoice)
    InvoiceShareOpened = 130,  // W5 slice 3: a user opened a share message for an invoice (not a delivery)
    BulkJobRun = 131,          // W5 slice 4: a catalog import or export job finished
    BackupEvidenceRecorded = 132, // W5 slice 6: a backup run or restore test result entered (owner)
    DiagnosticExported = 133,  // W5 slice 6: a redacted diagnostic file was exported
    DiagnosticDenied = 134,    // W5 slice 6: a diagnostic export was refused (not allowed for this user)
    LegalEntityChanged = 135,  // W6 F-84: a legal entity's name or GSTIN changed (owner); saved bills keep theirs
    StaffChanged = 136,        // W6-C06: a staff login switched off / on or its role changed (owner); earlier sign-ins stop working
    ProductBarcodeChanged = 137, // W7-4 (GAP-W7-003): a barcode added to, corrected on or removed from an item (owner / manager)
}