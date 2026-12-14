using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.HsnManagement.Create;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.HsnManagement.GetAll;

public class HsnCode_GetAll_Query : IRequest<Result<List<HsnCode_Response>>> { }

public class HsnCode_GetAll_Handler
    : IRequestHandler<HsnCode_GetAll_Query, Result<List<HsnCode_Response>>>
{
    private readonly IAppDbContext  _db;
    private readonly ITenantContext _tenant;

    public HsnCode_GetAll_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db = db; _tenant = tenant;
    }

    public async Task<Result<List<HsnCode_Response>>> Handle(
        HsnCode_GetAll_Query query, CancellationToken cancellationToken)
    {
        var list = await _db.HsnCodes
            .Where(h => h.TenantId == _tenant.TenantId)
            .OrderBy(h => h.Code)
            .ToListAsync(cancellationToken);

        return Result<List<HsnCode_Response>>.Success(
            list.Select(HsnCode_Create_Handler.Map).ToList());
    }
}