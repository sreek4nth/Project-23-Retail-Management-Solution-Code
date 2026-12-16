using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Settings;

// W1 NR-22 / ENG-01..09: versioned configuration with explicit inheritance.
// Precedence (most specific wins): User > Counter > Shop > LegalEntity > Group > platform default (code).
// Every change adds a new version; the previous one is kept with SupersededAt. Nothing is deleted.

public enum ConfigLevel
{
    Group = 1,        // the whole tenant; ScopeId = Guid.Empty
    LegalEntity = 2,
    Shop = 3,
    Counter = 4,
    User = 5,
}

public class ConfigurationValue : TenantAwareEntity
{
    public string Key { get; set; } = string.Empty;
    public ConfigLevel Level { get; set; }

    /// <summary>Id of the entity/shop/counter/user; Guid.Empty for Group level.</summary>
    public Guid ScopeId { get; set; }

    /// <summary>Normalised text value. Null means "override removed" (inherit again).</summary>
    public string? Value { get; set; }

    public int Version { get; set; }
    public bool IsCurrent { get; set; } = true;
    public Guid ChangedByUserId { get; set; }
    public DateTime? SupersededAt { get; set; }
}