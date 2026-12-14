using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Enums;
using MediatR;

namespace BoutiquePOS.Application.Features.Shifts.RecordCashMovement;

public class RecordCashMovement_Command : IRequest<Result<RecordCashMovement_Response>>
{
    public Guid                 ShiftId      { get; set; }
    public CashMovementType     Type         { get; set; }
    public CashMovementReason   Reason       { get; set; }
    public decimal              Amount       { get; set; }
    public string?              ReasonDetail { get; set; }
    public DateTime             OccurredAt   { get; set; } = DateTime.UtcNow;
}

public class RecordCashMovement_Response
{
    public Guid               CashMovementId   { get; set; }
    public Guid               ShiftId          { get; set; }
    public CashMovementType   Type             { get; set; }
    public CashMovementReason Reason           { get; set; }
    public decimal            Amount           { get; set; }
    public string?            ReasonDetail     { get; set; }
    public DateOnly           BusinessDate     { get; set; }
    public DateTime           OccurredAt       { get; set; }
    public Guid               RecordedByUserId { get; set; }
}