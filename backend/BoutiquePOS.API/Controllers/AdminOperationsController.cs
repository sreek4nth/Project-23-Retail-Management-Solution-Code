using System.Reflection;
using System.Text.Json;
using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.Admin;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

// W5 slice 6 (W5-07; NR-22; ADM-18, OPS-18, OPS-20): backup evidence and status, and the redacted diagnostic export.
// Any signed-in user may call these; the handlers allow only the owner (or super admin) and record a refused export.
//   GET  /api/admin/backup            status (from recorded evidence only) and the latest records
//   POST /api/admin/backup/records    record a backup run or a restore test (owner)
//   GET  /api/admin/diagnostics       download the redacted diagnostic file (owner)
[ApiController]
[Authorize]
[Route("api/admin")]
public class AdminOperationsController : ControllerBase
{
    private readonly IMediator _mediator;
    private readonly IHostEnvironment _env;

    public AdminOperationsController(IMediator mediator, IHostEnvironment env)
    {
        _mediator = mediator;
        _env = env;
    }

    [HttpGet("backup")]
    public async Task<IActionResult> Backup() => Reply(await _mediator.Send(new GetBackupOverview_Query()));

    [HttpPost("backup/records")]
    public async Task<IActionResult> Record([FromBody] RecordBackup_Command command) => Reply(await _mediator.Send(command));

    [HttpGet("diagnostics")]
    public async Task<IActionResult> Diagnostics()
    {
        var version = typeof(AdminOperationsController).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                      ?? typeof(AdminOperationsController).Assembly.GetName().Version?.ToString() ?? "unknown";
        var result = await _mediator.Send(new ExportDiagnostics_Query { AppVersion = version, Environment = _env.EnvironmentName });
        if (!result.IsSuccess || result.Data is null) return Reply(result);
        var json = JsonSerializer.SerializeToUtf8Bytes(result.Data, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            // W5.1-3 (GAP-W5-004 N-4): a downloaded JSON file, not HTML - keep '+' and similar characters readable.
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        return File(json, "application/json", $"diagnostics-{DateTime.UtcNow:yyyyMMdd-HHmmss}.json");
    }

    private IActionResult Reply<T>(Result<T> result)
    {
        if (result.IsSuccess) return Ok(result.Data);
        var body = new { error = result.Error, code = result.Code };
        return result.Code == AdminErrors.Forbidden ? StatusCode(StatusCodes.Status403Forbidden, body) : BadRequest(body);
    }
}
