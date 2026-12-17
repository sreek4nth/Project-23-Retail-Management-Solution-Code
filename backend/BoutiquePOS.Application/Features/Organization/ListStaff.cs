using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Organization;

// W1 slice 4c: active managers and cashiers of the current group, so the owner can choose who gets access.
// Owners and super admins are not listed: they already have all shops.

public class ListStaff_Query : IRequest<Result<List<StaffMember_Response>>> { }

public class StaffMember_Response
{
    public Guid Id { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public UserRole Role { get; set; }
}

public class ListStaff_Handler : IRequestHandler<ListStaff_Query, Result<List<StaffMember_Response>>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenant;

    public ListStaff_Handler(IAppDbContext context, ITenantContext tenant)
    {
        _context = context;
        _tenant = tenant;
    }

    public async Task<Result<List<StaffMember_Response>>> Handle(ListStaff_Query request, CancellationToken cancellationToken)
    {
        // Users are not tenant-filtered by EF, so check the tenant explicitly.
        var staff = await _context.Users.AsNoTracking()
            .Where(u => u.TenantId == _tenant.TenantId && u.IsActive
                        && (u.Role == UserRole.StoreManager || u.Role == UserRole.Cashier))
            .OrderBy(u => u.FullName).ThenBy(u => u.Email)
            .Select(u => new StaffMember_Response { Id = u.Id, FullName = u.FullName, Email = u.Email, Role = u.Role })
            .ToListAsync(cancellationToken);

        return Result<List<StaffMember_Response>>.Success(staff);
    }
}