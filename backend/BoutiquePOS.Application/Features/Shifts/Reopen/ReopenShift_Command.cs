using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Enums;
using MediatR;

namespace BoutiquePOS.Application.Features.Shifts.Reopen;

public class ReopenShift_Command : IRequest<Result<ReopenShift_Response>>
{
    public Guid    ShiftId               { get; set; }
    public string  Reason                { get; set; } = string.Empty;
    public Guid    ReopenApprovalTokenId { get; set; }
}

public class ReopenShift_Response
{
    public Guid       ShiftId    { get; set; }
    public ShiftStatus Status    { get; set; }
    public DateTime   ReopenedAt { get; set; }
}