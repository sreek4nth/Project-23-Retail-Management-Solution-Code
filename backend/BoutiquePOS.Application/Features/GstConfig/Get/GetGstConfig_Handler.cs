using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.GstConfig.Get;

public class GetGstConfig_Query : IRequest<Result<GetGstConfig_Response>> { }

public class GetGstConfig_Response
{
    public Guid     Id                    { get; set; }
    public string   GstRegistrationNumber { get; set; } = string.Empty;
    public string   LegalBusinessName     { get; set; } = string.Empty;
    public bool     IsInterStateEnabled   { get; set; }
    public string   DefaultGstType        { get; set; } = string.Empty;
    public bool     IsActive              { get; set; }
    public DateTime CreatedAt             { get; set; }
    public DateTime UpdatedAt             { get; set; }
}

public class GetGstConfig_Handler
    : IRequestHandler<GetGstConfig_Query, Result<GetGstConfig_Response>>
{
    private readonly IAppDbContext  _db;
    private readonly ITenantContext _tenant;

    public GetGstConfig_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db = db; _tenant = tenant;
    }

    public async Task<Result<GetGstConfig_Response>> Handle(
        GetGstConfig_Query query, CancellationToken cancellationToken)
    {
        var config = await _db.GstConfigurations
            .FirstOrDefaultAsync(
                g => g.TenantId == _tenant.TenantId && g.IsActive,
                cancellationToken);

        if (config is null)
            return Result<GetGstConfig_Response>.Failure("GST configuration not found.");

        return Result<GetGstConfig_Response>.Success(new GetGstConfig_Response
        {
            Id                    = config.Id,
            GstRegistrationNumber = config.GstRegistrationNumber,
            LegalBusinessName     = config.LegalBusinessName,
            IsInterStateEnabled   = config.IsInterStateEnabled,
            DefaultGstType        = config.DefaultGstType.ToString(),
            IsActive              = config.IsActive,
            CreatedAt             = config.CreatedAt,
            UpdatedAt             = config.UpdatedAt ?? config.CreatedAt,
        });
    }
}