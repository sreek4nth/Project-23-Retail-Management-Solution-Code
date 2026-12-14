using BoutiquePOS.Application.Features.Integrations.GetProviders;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Integrations.GetProviders;

public class GetProviders_Handler : IRequestHandler<GetProviders_Query, List<GetProviders_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;

    public GetProviders_Handler(IAppDbContext context, ITenantContext tenantContext)
    {
        _context = context;
        _tenantContext = tenantContext;
    }

    public async Task<List<GetProviders_Response>> Handle(GetProviders_Query request, CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        return await _context.IntegrationProviders
            .Where(p => p.TenantId == tenantId)
            .Include(p => p.Credentials)
            .Select(p => new GetProviders_Response(
                p.Id,
                p.ProviderType,
                p.DisplayName,
                p.IsEnabled,
                p.LastTestedAt,
                p.LastTestSucceeded,
                p.Credentials.Select(c => c.CredentialKey).ToList()))
            .ToListAsync(cancellationToken);
    }
}
