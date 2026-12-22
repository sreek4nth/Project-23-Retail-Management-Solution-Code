using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Enums;
using FluentValidation;
using MediatR;

namespace BoutiquePOS.Application.Features.SupplierPayments;

public class RecordSupplierPayment_Command : IRequest<Result<RecordSupplierPayment_Response>>
{
    public Guid SupplierId { get; set; }
    public DateOnly PaymentDate { get; set; }
    public decimal Amount { get; set; }
    public PaymentMode PaymentMode { get; set; }
    public string? Reference { get; set; }
    public string? Remarks { get; set; }
    /// <summary>W4 slice 1: the shop whose books pay the supplier when there is no open shift (else the shift's shop).</summary>
    public Guid? ShopId { get; set; }

    /// <summary>
    /// C4 final run (09 Dec 2026, G-11): optional idempotency key, taken from the
    /// Idempotency-Key header by the controller (same convention as sales and
    /// exchanges). Same key + same request replays the stored response instead of
    /// recording a second payment; same key + different request is refused.
    /// </summary>
    public string? OperationKey { get; set; }
}

public class RecordSupplierPayment_Validator : AbstractValidator<RecordSupplierPayment_Command>
{
    public RecordSupplierPayment_Validator()
    {
        RuleFor(x => x.OperationKey)
            .Length(8, 64).WithMessage("Idempotency-Key must be 8 to 64 characters.")
            .Matches("^[A-Za-z0-9_-]+$").WithMessage("Idempotency-Key may contain only letters, digits, hyphen and underscore.")
            .When(x => !string.IsNullOrWhiteSpace(x.OperationKey));
    }
}

public class RecordSupplierPayment_Response
{
    public Guid SupplierPaymentId { get; set; }
    public decimal Amount { get; set; }
    public decimal SupplierBalanceAfter { get; set; }
    public bool IsReplay { get; set; }
}