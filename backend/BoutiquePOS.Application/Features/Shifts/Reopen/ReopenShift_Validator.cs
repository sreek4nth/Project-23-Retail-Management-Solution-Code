using FluentValidation;

namespace BoutiquePOS.Application.Features.Shifts.Reopen;

public class ReopenShift_Validator : AbstractValidator<ReopenShift_Command>
{
    public ReopenShift_Validator()
    {
        RuleFor(x => x.ShiftId)
            .NotEmpty().WithMessage("Shift is required.");

        RuleFor(x => x.Reason)
            .NotEmpty().WithMessage("Reopen reason is required.")
            .MaximumLength(500).WithMessage("Reopen reason must be 500 characters or fewer.");

        RuleFor(x => x.ReopenApprovalTokenId)
            .NotEmpty().WithMessage("Manager approval token is required to reopen a shift.");
    }
}