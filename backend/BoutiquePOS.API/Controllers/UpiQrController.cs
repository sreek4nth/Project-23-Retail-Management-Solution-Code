using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Features.Payments;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

// W5 slice 0 (W4 review 5.4, GAP-W4-001): a shop's static UPI QR picture (bank-issued).
//   GET    /api/payments/upi-qr?shopId    staff who can sell at the shop, or an owner/manager of it
//   PUT    /api/payments/upi-qr           owner only; PNG/JPEG up to 300 KB; confirms the UPI ID on the picture
//   DELETE /api/payments/upi-qr?shopId&reason  owner only; history kept
[ApiController]
[Authorize]
[Route("api/payments/upi-qr")]
public class UpiQrController : ControllerBase
{
    private readonly IMediator _mediator;
    public UpiQrController(IMediator mediator) => _mediator = mediator;

    [Authorize(Policy = PolicyNames.RequireCashier)]
    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] Guid shopId) => Reply(await _mediator.Send(new GetUpiQr_Query { ShopId = shopId }));

    [Authorize(Policy = PolicyNames.RequireOwner)]
    [HttpPut]
    [RequestSizeLimit(512 * 1024)]
    public async Task<IActionResult> Set([FromBody] SetUpiQr_Command command) => Reply(await _mediator.Send(command));

    [Authorize(Policy = PolicyNames.RequireOwner)]
    [HttpDelete]
    public async Task<IActionResult> Remove([FromQuery] Guid shopId, [FromQuery] string reason)
        => Reply(await _mediator.Send(new RemoveUpiQr_Command { ShopId = shopId, Reason = reason }));

    private IActionResult Reply(BoutiquePOS.Application.Common.Result<UpiQrItem> result)
    {
        if (result.IsSuccess) return Ok(result.Data);
        return result.Code switch
        {
            UpiQrErrors.Forbidden => StatusCode(StatusCodes.Status403Forbidden, new { error = result.Error, code = result.Code }),
            UpiQrErrors.NotFound => NotFound(new { error = result.Error, code = result.Code }),
            _ => BadRequest(new { error = result.Error, code = result.Code }),
        };
    }
}
