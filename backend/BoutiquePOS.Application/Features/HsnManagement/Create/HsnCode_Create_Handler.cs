using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities.Tax;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.HsnManagement.Create;

public class HsnCode_Create_Command : IRequest<Result<HsnCode_Response>>
{
    public string  HsnCode        { get; set; } = string.Empty;
    public string  Description    { get; set; } = string.Empty;
    public decimal GstRatePercent { get; set; }
}

public class HsnCode_Response
{
    public Guid     Id             { get; set; }
    public string   HsnCode        { get; set; } = string.Empty;
    public string   Description    { get; set; } = string.Empty;
    public decimal  GstRatePercent { get; set; }
    public bool     IsActive       { get; set; }
    public DateTime CreatedAt      { get; set; }
    public DateTime UpdatedAt      { get; set; }
}

public class HsnCode_Create_Validator : AbstractValidator<HsnCode_Create_Command>
{
    public HsnCode_Create_Validator()
    {
        RuleFor(x => x.HsnCode)
            .NotEmpty().WithMessage("HSN code is required.")
            .Matches(@"^\d{4,8}$").WithMessage("HSN code must be 4 to 8 digits.");
        RuleFor(x => x.Description).NotEmpty();
        RuleFor(x => x.GstRatePercent).InclusiveBetween(0m, 100m);
    }
}

public class HsnCode_Create_Handler
    : IRequestHandler<HsnCode_Create_Command, Result<HsnCode_Response>>
{
    private readonly IAppDbContext    _db;
    private readonly ITenantContext   _tenant;
    private readonly IAuditLogService _audit;

    public HsnCode_Create_Handler(
        IAppDbContext db, ITenantContext tenant, IAuditLogService audit)
    {
        _db = db; _tenant = tenant; _audit = audit;
    }

    public async Task<Result<HsnCode_Response>> Handle(
        HsnCode_Create_Command command, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        var exists = await _db.HsnCodes.AnyAsync(
            h => h.TenantId == tenantId && h.Code == command.HsnCode.Trim(),
            cancellationToken);

        if (exists)
            return Result<HsnCode_Response>.Failure(
                $"HSN code '{command.HsnCode}' already exists.");

        var entity = new HsnCode
        {
            TenantId       = tenantId,
            Code           = command.HsnCode.Trim(),
            Description    = command.Description.Trim(),
            GstRatePercent = command.GstRatePercent,
        };

        _db.HsnCodes.Add(entity);
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.LogAsync(AuditAction.HsnCodeCreated, "HsnCode",
            $"HSN '{entity.Code}' created at {entity.GstRatePercent}%.",
            entity.Id, cancellationToken);

        return Result<HsnCode_Response>.Success(Map(entity));
    }

    public static HsnCode_Response Map(HsnCode h) => new()
    {
        Id             = h.Id,
        HsnCode        = h.Code,
        Description    = h.Description,
        GstRatePercent = h.GstRatePercent,
        IsActive       = h.IsActive,
        CreatedAt      = h.CreatedAt,
        UpdatedAt      = h.UpdatedAt ?? h.CreatedAt,
    };
}