// BoutiquePOS.API/Controllers/DashboardController.cs
// Phase 6 — Refactored from direct BoutiqueDbContext queries to CQRS via MediatR.
// The /dashboard/summary endpoint now returns the full extended KPI set.
// The debug-invoices endpoint is removed (Phase 5 debug artefact).
// The /dashboard/shell endpoint is retained as a lightweight health check.

using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Features.Reports.Dashboard;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = PolicyNames.RequireCashier)]
public class DashboardController : ControllerBase
{
    private readonly ISender _sender;

    public DashboardController(ISender sender)
    {
        _sender = sender;
    }

    /// <summary>
    /// Returns extended business KPIs: today/week/month sales,
    /// product and customer counts, low-stock alert count, return impact.
    /// All values sourced from real tenant data — no fake values.
    /// </summary>
    [HttpGet("summary")]
    public async Task<IActionResult> GetSummary(CancellationToken ct)
    {
        // W5.1-0a (GAP-W5-001): the figures cover the user's shops only (LimitedToYourShops says so).
        var result = await _sender.Send(new GetDashboardSummary_Query(), ct);
        return result.IsSuccess ? Ok(result.Data) : BadRequest(result.Error);
    }

    /// <summary>
    /// Lightweight shell check — returns tenant and user identity from the JWT.
    /// Retained for integration test convenience.
    /// </summary>
    [HttpGet("shell")]
    public IActionResult GetShell()
    {
        var tenantId = User.FindFirst("tenantId")?.Value;
        var email    = User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value;

        return Ok(new
        {
            message   = "BoutiquePOS Dashboard — Phase 6",
            tenantId,
            userEmail = email,
        });
    }
}