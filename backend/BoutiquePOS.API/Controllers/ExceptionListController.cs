using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Features.ExceptionList;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

// W4 slice 7 (OPS-08; check W4-06): inventory and payment exception list (read only), owner or manager.
[ApiController]
[Route("api/exceptions")]
[Authorize(Policy = PolicyNames.OwnerOrManager)]
public class ExceptionListController : ControllerBase
{
    private readonly IMediator _mediator;
    public ExceptionListController(IMediator mediator) => _mediator = mediator;

    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] Guid? shopId)
    {
        var result = await _mediator.Send(new GetExceptions_Query { ShopId = shopId });
        if (result.IsSuccess) return Ok(result.Data);
        return result.Code is "exceptions_forbidden" or "shop_not_allowed"
            ? StatusCode(StatusCodes.Status403Forbidden, new { error = result.Error, code = result.Code })
            : BadRequest(new { error = result.Error, code = result.Code });
    }
}
