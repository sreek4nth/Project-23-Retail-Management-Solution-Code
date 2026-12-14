using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities.Audit;

public class AuditLog
{
    public Guid        Id          { get; set; } = Guid.NewGuid();
    public Guid        TenantId    { get; set; }
    public Guid        UserId      { get; set; }
    public string      UserRole    { get; set; } = string.Empty;
    public AuditAction Action      { get; set; }
    public string      EntityType  { get; set; } = string.Empty;
    public Guid?       EntityId    { get; set; }
    public string      Description { get; set; } = string.Empty;
    public DateTime    OccurredAt  { get; set; } = DateTime.UtcNow;
    public string?     IpAddress   { get; set; }
}