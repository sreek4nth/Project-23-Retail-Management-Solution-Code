using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.CustomerCredit.RequestCreditLimitChange;

public class RequestCreditLimitChange_Command : IRequest<Result<RequestCreditLimitChange_Response>>
{
    public Guid CustomerId { get; set; }
    public decimal RequestedAmount { get; set; }
    public string? Notes { get; set; }
}