using FluentValidation;

namespace BoutiquePOS.Application.Features.Shifts.OpenShift;

public class OpenShift_Validator : AbstractValidator<OpenShift_Command>
{
    public OpenShift_Validator()
    {
        // C4 P0-6: StoreId is optional (the shop's single store is resolved/pinned
        // by the handler); CashierUserId is optional (defaults to the caller).

        RuleFor(x => x.OpeningFloat)
            .GreaterThanOrEqualTo(0).WithMessage("Opening float cannot be negative.")
            .LessThanOrEqualTo(10000000).WithMessage("Opening float exceeds the permitted maximum.");
    }
}