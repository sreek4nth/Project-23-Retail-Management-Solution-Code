using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public class HealthController : ControllerBase
{
    [HttpGet]
    public IActionResult Get()
    {
        return Ok(new
        {
            status = "BoutiquePOS API is running",
            timestamp = DateTime.UtcNow,
            version = "Phase 0"
        });
    }
}