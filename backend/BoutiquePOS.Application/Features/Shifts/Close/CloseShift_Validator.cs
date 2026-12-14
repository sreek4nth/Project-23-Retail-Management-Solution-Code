using FluentValidation;

namespace BoutiquePOS.Application.Features.Shifts.Close;

public class CloseShift_Validator : AbstractValidator<CloseShift_Command>
{
    public CloseShift_Validator()
    {
        RuleFor(x => x.ShiftId)
            .NotEmpty().WithMessage("Shift is required.");

        RuleFor(x => x.CountedCash)
            .GreaterThanOrEqualTo(0).WithMessage("Counted cash cannot be negative.")
            .LessThanOrEqualTo(10000000).WithMessage("Counted cash exceeds the permitted maximum.");

        RuleFor(x => x.VarianceReason)
            .MaximumLength(500).WithMessage("Variance reason must be 500 characters or fewer.");
    }
}