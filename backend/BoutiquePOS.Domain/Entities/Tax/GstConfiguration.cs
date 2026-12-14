using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities.Tax;

public class GstConfiguration : TenantAwareEntity
{
    public string  GstRegistrationNumber { get; set; } = string.Empty;
    public string  LegalBusinessName     { get; set; } = string.Empty;
    public bool    IsInterStateEnabled   { get; set; }
    public GstType DefaultGstType        { get; set; } = GstType.Intrastate;
    public bool    IsActive              { get; set; } = true;
    public Guid    CreatedByUserId       { get; set; }
}