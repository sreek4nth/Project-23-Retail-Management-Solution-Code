using BoutiquePOS.Domain.Enums;
using FluentValidation;

namespace BoutiquePOS.Application.Features.Shifts.RecordCashMovement;

public class RecordCashMovement_Validator : AbstractValidator<RecordCashMovement_Command>
{
    public RecordCashMovement_Validator()
    {
        RuleFor(x => x.ShiftId)
            .NotEmpty().WithMessage("Shift is required.");

        RuleFor(x => x.Amount)
            .GreaterThan(0).WithMessage("Amount must be greater than zero.")
            .LessThanOrEqualTo(10000000).WithMessage("Amount exceeds the permitted maximum.");

        RuleFor(x => x.ReasonDetail)
            .MaximumLength(500).WithMessage("Reason detail must be 500 characters or fewer.");

        RuleFor(x => x.ReasonDetail)
            .NotEmpty().WithMessage("Reason detail is required when reason is Other.")
            .When(x => x.Reason == CashMovementReason.Other);
    }
}