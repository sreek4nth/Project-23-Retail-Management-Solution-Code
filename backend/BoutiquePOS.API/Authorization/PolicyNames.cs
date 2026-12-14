namespace BoutiquePOS.API.Authorization;

public static class PolicyNames
{
    public const string RequireSuperAdmin = "RequireSuperAdmin";
    public const string RequireOwner      = "RequireOwner";
    public const string RequireManager    = "RequireManager";
    public const string RequireCashier    = "RequireCashier";

    // Phase 8 — Supplier Management
    public const string OwnerOrManager    = "OwnerOrManager";
}