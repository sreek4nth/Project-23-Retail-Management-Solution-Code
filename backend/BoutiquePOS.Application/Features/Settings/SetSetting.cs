using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities.Settings;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Settings;

// W1 NR-22 / ENG-01..05, ENG-09: set or clear one setting at one level. Owner only (controller policy).
// A change supersedes the current version and adds a new one; the audit shows before -> after
// (secrets shown as ***). Clearing (Value = null) removes the override so the level inherits again.

public class SetSetting_Command : IRequest<Result<SettingVersion_Response>>
{
    public string Key { get; set; } = string.Empty;
    public ConfigLevel Level { get; set; }
    /// <summary>Guid.Empty for Group level; otherwise the entity/shop/counter/user id.</summary>
    public Guid ScopeId { get; set; }
    /// <summary>New value; null clears the override at this level.</summary>
    public string? Value { get; set; }
}

public class SetSetting_Validator : AbstractValidator<SetSetting_Command>
{
    public SetSetting_Validator()
    {
        RuleFor(x => x.Key).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Level).IsInEnum();
        RuleFor(x => x.ScopeId)
            .Must((cmd, scopeId) => cmd.Level == ConfigLevel.Group ? scopeId == Guid.Empty : scopeId != Guid.Empty)
            .WithMessage("ScopeId must be empty for Group level and set for every other level.");
    }
}

public class SetSetting_Handler : IRequestHandler<SetSetting_Command, Result<SettingVersion_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;
    private readonly ISettingRegistry _registry;

    public SetSetting_Handler(IAppDbContext context, ITenantContext tenant, ICurrentUserContext user,
        IAuditLogService audit, ISettingRegistry registry)
    {
        _context = context;
        _tenant = tenant;
        _user = user;
        _audit = audit;
        _registry = registry;
    }

    public async Task<Result<SettingVersion_Response>> Handle(SetSetting_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        var definition = _registry.Find(request.Key);
        if (definition is null)
            return Result<SettingVersion_Response>.Failure($"Unknown setting '{request.Key}'.", "UNKNOWN_KEY");
        if (!definition.AllowedLevels.Contains(request.Level))
            return Result<SettingVersion_Response>.Failure($"'{request.Key}' cannot be set at {request.Level} level.", "LEVEL_NOT_ALLOWED");

        string? newValue = null;
        if (request.Value is not null)
        {
            var (normalized, error) = definition.Normalize(request.Value);
            if (error is not null)
                return Result<SettingVersion_Response>.Failure(error, "INVALID_VALUE");
            newValue = normalized;
        }

        if (!await ScopeExistsAsync(request.Level, request.ScopeId, tenantId, cancellationToken))
            return Result<SettingVersion_Response>.Failure($"{request.Level} not found.", "NOT_FOUND");

        var current = await _context.ConfigurationValues
            .Where(v => v.TenantId == tenantId && v.Key == request.Key && v.Level == request.Level
                        && v.ScopeId == request.ScopeId && v.IsCurrent)
            .FirstOrDefaultAsync(cancellationToken);

        if (current is null && newValue is null)
            return Result<SettingVersion_Response>.Failure("There is no override to clear at this level.", "NOTHING_TO_CLEAR");
        if (current is not null && current.Value == newValue)
            return Result<SettingVersion_Response>.Success(SettingVersion_Response.From(current, definition));

        var lastVersion = await _context.ConfigurationValues
            .Where(v => v.TenantId == tenantId && v.Key == request.Key && v.Level == request.Level && v.ScopeId == request.ScopeId)
            .MaxAsync(v => (int?)v.Version, cancellationToken) ?? 0;

        var now = DateTime.UtcNow;
        var before = current?.Value;
        if (current is not null)
        {
            current.IsCurrent = false;
            current.SupersededAt = now;
        }

        // A clear is stored as a version with Value = null and IsCurrent = false, so history shows it.
        var version = new ConfigurationValue
        {
            TenantId = tenantId,
            Key = request.Key,
            Level = request.Level,
            ScopeId = request.ScopeId,
            Value = newValue,
            Version = lastVersion + 1,
            IsCurrent = newValue is not null,
            SupersededAt = newValue is null ? now : null,
            ChangedByUserId = _user.UserId,
        };
        _context.ConfigurationValues.Add(version);

        _audit.LogInTransaction(AuditAction.ConfigurationChanged, nameof(ConfigurationValue),
            $"{request.Key} at {request.Level} {request.ScopeId}: {definition.Display(before)} -> {definition.Display(newValue)} (v{version.Version})",
            version.Id);
        await _context.SaveChangesAsync(cancellationToken);

        return Result<SettingVersion_Response>.Success(SettingVersion_Response.From(version, definition));
    }

    private async Task<bool> ScopeExistsAsync(ConfigLevel level, Guid scopeId, Guid tenantId, CancellationToken ct) => level switch
    {
        ConfigLevel.Group => true,
        ConfigLevel.LegalEntity => await _context.LegalEntities.AnyAsync(e => e.Id == scopeId && e.TenantId == tenantId && e.IsActive, ct),
        ConfigLevel.Shop => await _context.Shops.AnyAsync(s => s.Id == scopeId && s.TenantId == tenantId && s.IsActive, ct),
        ConfigLevel.Counter => await _context.Counters.AnyAsync(c => c.Id == scopeId && c.TenantId == tenantId && c.IsActive, ct),
        ConfigLevel.User => await _context.Users.AnyAsync(u => u.Id == scopeId && u.TenantId == tenantId && u.IsActive, ct),
        _ => false,
    };
}

public class SettingVersion_Response
{
    public string Key { get; set; } = string.Empty;
    public ConfigLevel Level { get; set; }
    public Guid ScopeId { get; set; }
    public string? Value { get; set; }
    public int Version { get; set; }
    public bool IsCurrent { get; set; }
    public Guid ChangedByUserId { get; set; }
    public DateTime ChangedAt { get; set; }

    public static SettingVersion_Response From(ConfigurationValue v, SettingDefinition d) => new()
    {
        Key = v.Key, Level = v.Level, ScopeId = v.ScopeId,
        Value = d.IsSecret && v.Value is not null ? "***" : v.Value,
        Version = v.Version, IsCurrent = v.IsCurrent, ChangedByUserId = v.ChangedByUserId, ChangedAt = v.CreatedAt,
    };
}