using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

// W7-0 (W7-03, UX-08; release gate G-03): which build is running, for the first-day smoke check and the admin centre.
//   GET /api/system/build   any signed-in user: { revision, environment }
// Not on the anonymous health endpoints, so the revision is not shown to anyone who is not signed in.
[ApiController]
[Authorize]
[Route("api/system")]
public class SystemController : ControllerBase
{
    private readonly IHostEnvironment _env;

    public SystemController(IHostEnvironment env) => _env = env;

    [HttpGet("build")]
    public IActionResult Build() => Ok(new { revision = BuildInfo.Revision, environment = _env.EnvironmentName });
}
