using FluentValidation;

namespace BoutiquePOS.Application.Features.ShopConfig.Setup;

public class SetupShopConfig_Validator : AbstractValidator<SetupShopConfig_Command>
{
    public SetupShopConfig_Validator()
    {
        RuleFor(x => x.BusinessDayCutoffLocal)
            .Must(ts => ts >= TimeSpan.Zero && ts < TimeSpan.FromDays(1))
            .WithMessage("Business day cutoff must be between 00:00 and 23:59.")
            .Must(ts => ts.Seconds == 0 && ts.Milliseconds == 0)
            .WithMessage("Business day cutoff must use whole-minute granularity (no seconds or milliseconds).");

        RuleFor(x => x.TimezoneId)
            .NotEmpty().WithMessage("Timezone is required.")
            .MaximumLength(100)
            .Must(BeValidTimezone).WithMessage("Timezone is not recognized by the system.");

        RuleFor(x => x.CashierCashVarianceLimit)
            .GreaterThanOrEqualTo(0).WithMessage("Cash variance limit cannot be negative.")
            .LessThanOrEqualTo(100000).WithMessage("Cash variance limit exceeds the permitted maximum.");

        RuleFor(x => x.CashierReturnApprovalLimit!.Value)
            .GreaterThanOrEqualTo(0).WithMessage("Return approval limit cannot be negative.")
            .LessThanOrEqualTo(10000000).WithMessage("Return approval limit exceeds the permitted maximum.")
            .When(x => x.CashierReturnApprovalLimit.HasValue);
    }

    private static bool BeValidTimezone(string timezoneId)
    {
        if (string.IsNullOrWhiteSpace(timezoneId)) return false;
        return TimeZoneInfo.TryFindSystemTimeZoneById(timezoneId, out _);
    }
}