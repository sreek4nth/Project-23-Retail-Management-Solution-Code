namespace BoutiquePOS.Application.Features.Tenants.SelfProvision;

public class Tenant_SelfProvision_Response
{
    public Guid TenantId { get; set; }
    public string TenantSlug { get; set; } = string.Empty;
    public Guid UserId { get; set; }
    public string Email { get; set; } = string.Empty;
    public string Token { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
}