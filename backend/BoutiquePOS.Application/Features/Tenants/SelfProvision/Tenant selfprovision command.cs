using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.Tenants.SelfProvision;

/// <summary>
/// Creates a brand-new Tenant plus its first BoutiqueOwner user in a single call.
/// This is the missing "sign up" path — previously the only way to create a Tenant
/// row was a direct SQL insert (see Phase 9/10 Known Gaps). Auth_Register_* still
/// exists unchanged for adding additional users to an already-existing tenant.
/// </summary>
public class Tenant_SelfProvision_Command : IRequest<Result<Tenant_SelfProvision_Response>>
{
    // Tenant fields
    public string BusinessName { get; set; } = string.Empty;
    public string TenantSlug { get; set; } = string.Empty;

    // First user (becomes BoutiqueOwner) fields
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}