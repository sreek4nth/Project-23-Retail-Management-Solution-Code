using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Entities.Returns;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities.Billing;

/// <summary>
/// One row per payment mode used to settle a Sale. A single-mode payment has
/// exactly one row; a split payment (e.g. part Cash, part UPI) has multiple rows
/// that must sum to the Payment's TotalAmount — enforced by PaymentValidator.
/// NOTE: Not yet registered in BoutiqueDbContext — see Payment.cs note.
/// </summary>
public class PaymentSplit : TenantAwareEntity
{
    public Guid PaymentId { get; set; }
    public PaymentMode PaymentMode { get; set; }
    public decimal Amount { get; set; }

    /// <summary>Transaction/reference number for UPI or Card payments. Not required for Cash.</summary>
    public string? ReferenceNumber { get; set; }

    // C3 DEC-04: tender accounting. Cash only; null for UPI/Card.
    public decimal? CashReceived { get; set; }
    public decimal? CashApplied { get; set; }
    public decimal? ChangeGiven { get; set; }

    // C3 DEC-04: operator / approval code for UPI or Card transactions.
    public string? Operator { get; set; }

    // C3 DEC-04: manual-vs-verified distinction (see code comments in main body).
    // Defaults to true; false reserved for C4/C5 gateway verification.
    public bool IsManual { get; set; } = true;

    // C4 ADR 007 — set only when PaymentMode = ExchangeCredit. Identifies the
    // SaleReturn whose reservations this credit split settles.
    public Guid? ExchangeSaleReturnId { get; set; }

    public Payment Payment { get; set; } = null!;
    public SaleReturn? ExchangeSaleReturn { get; set; }
}
