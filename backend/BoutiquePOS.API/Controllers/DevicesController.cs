using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.Admin;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

// W5.1-2a (W5.1-02; HW-02, HW-03, HW-07, HW-08): scanner and printer profiles. Any signed-in user may call these;
// the handlers decide (owner: all; manager: shops they may manage; everyone: the profiles of their own counter).
//   GET  /api/devices               list (owner / manager)
//   GET  /api/devices/my-counter    the active scanner and printer profile for my open shift
//   POST /api/devices               add, or save a new version (with expectedVersion)
//   POST /api/devices/{id}/test     record a test result (Passed / Failed + note)
[ApiController]
[Authorize]
[Route("api/devices")]
public class DevicesController : ControllerBase
{
    private readonly IMediator _mediator;
    public DevicesController(IMediator mediator) => _mediator = mediator;

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct) => Reply(await _mediator.Send(new ListDeviceProfiles_Query(), ct));

    [HttpGet("my-counter")]
    public async Task<IActionResult> MyCounter(CancellationToken ct) => Reply(await _mediator.Send(new GetDevicesForMyCounter_Query(), ct));

    [HttpPost]
    public async Task<IActionResult> Save([FromBody] SaveDeviceProfile_Command command, CancellationToken ct) => Reply(await _mediator.Send(command, ct));

    [HttpPost("{id:guid}/test")]
    public async Task<IActionResult> Test(Guid id, [FromBody] RecordDeviceTest_Command command, CancellationToken ct)
    {
        command.Id = id;
        return Reply(await _mediator.Send(command, ct));
    }

    private IActionResult Reply<T>(Result<T> result)
    {
        if (result.IsSuccess) return Ok(result.Data);
        var body = new { error = result.Error, code = result.Code };
        return result.Code switch
        {
            DeviceErrors.Forbidden => StatusCode(StatusCodes.Status403Forbidden, body),
            DeviceErrors.NotFound => NotFound(body),
            DeviceErrors.Changed => Conflict(body),
            _ => BadRequest(body),
        };
    }
}
