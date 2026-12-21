using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Enums;
using MediatR;

namespace BoutiquePOS.Application.Features.Shifts.OpenShift;

public class OpenShift_Command : IRequest<Result<OpenShift_Response>>
{
    public Guid    StoreId       { get; set; }
    public Guid    CashierUserId { get; set; }
    public decimal OpeningFloat  { get; set; }

    // W2 slice 2a (GAP-W1-021): required once the group has shops.
    public Guid?   ShopId        { get; set; }
    public Guid?   CounterId     { get; set; }
}

public class OpenShift_Response
{
    public Guid       ShiftId       { get; set; }
    public Guid       StoreId       { get; set; }
    public Guid?      ShopId        { get; set; }
    public Guid?      CounterId     { get; set; }
    public Guid       CashierUserId { get; set; }
    public DateTime   OpenedAt      { get; set; }
    public DateOnly   BusinessDate  { get; set; }
    public decimal    OpeningFloat  { get; set; }
    public ShiftStatus Status       { get; set; }
}