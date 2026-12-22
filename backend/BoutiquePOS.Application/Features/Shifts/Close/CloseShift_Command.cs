using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.Shifts.Close;

public class CloseShift_Command : IRequest<Result<CloseShift_Response>>
{
    public Guid    ShiftId                 { get; set; }
    public decimal CountedCash             { get; set; }
    public Guid?   VarianceApprovalTokenId { get; set; }
    public string? VarianceReason          { get; set; }

    // W4 slice 5: optional note-by-note count; when given it must add up to CountedCash.
    public List<BoutiquePOS.Application.Common.Shifts.DenominationCount>? Denominations { get; set; }
}

public class CloseShift_Response
{
    public Guid     ShiftCloseId         { get; set; }
    public int      Version              { get; set; }
    public decimal  ExpectedCash         { get; set; }
    public decimal  CountedCash          { get; set; }
    public decimal  Variance             { get; set; }
    public string   BusinessDatesTouched { get; set; } = string.Empty;
    public List<BoutiquePOS.Application.Common.Shifts.DenominationCount>? Denominations { get; set; }
}