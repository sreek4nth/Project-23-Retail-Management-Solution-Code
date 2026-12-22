using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.Deliveries;
using BoutiquePOS.Domain.Entities.Inventory;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

// W4 slice 6 (NR-03, NR-14, OPS-08; checks W4-01, W4-04): cross-shop delivery. Every signed-in staff member may
// call these; the handlers check the shop permissions (Sell or ManageStock at the right shop; cancel = owner or
// manager of the billing shop) and show only tasks of shops the user can see.
[ApiController]
[Route("api/deliveries")]
[Authorize(Policy = PolicyNames.RequireCashier)]
public class DeliveriesController : ControllerBase
{
    private readonly IMediator _mediator;
    public DeliveriesController(IMediator mediator) => _mediator = mediator;

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] Guid? shopId, [FromQuery] DeliveryTaskState? state, [FromQuery] Guid? saleId)
        => Reply(await _mediator.Send(new ListDeliveries_Query { ShopId = shopId, State = state, SaleId = saleId }));

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id) => Reply(await _mediator.Send(new GetDelivery_Query { DeliveryTaskId = id }));

    [HttpGet("bill")]
    public async Task<IActionResult> Bill([FromQuery] string invoiceNumber)
        => Reply(await _mediator.Send(new GetDeliverableBill_Query { InvoiceNumber = invoiceNumber }));

    [HttpGet("places")]
    public async Task<IActionResult> Places([FromQuery] Guid saleId)
        => Reply(await _mediator.Send(new GetDeliveryPlaces_Query { SaleId = saleId }));

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateDeliveryTask_Command command) => Reply(await _mediator.Send(command));

    [HttpPost("{id:guid}/delivered")]
    public async Task<IActionResult> Delivered(Guid id, [FromBody] DeliveryTextBody body)
        => Reply(await _mediator.Send(new ChangeDelivery_Command { DeliveryTaskId = id, Step = DeliveryStep.Delivered, Text = body.Text }));

    [HttpPost("{id:guid}/failed")]
    public async Task<IActionResult> Failed(Guid id, [FromBody] DeliveryTextBody body)
        => Reply(await _mediator.Send(new ChangeDelivery_Command { DeliveryTaskId = id, Step = DeliveryStep.Failed, Text = body.Text }));

    [HttpPost("{id:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid id, [FromBody] DeliveryTextBody body)
        => Reply(await _mediator.Send(new ChangeDelivery_Command { DeliveryTaskId = id, Step = DeliveryStep.Cancel, Text = body.Text }));

    public class DeliveryTextBody
    {
        public string? Text { get; set; }
    }

    private IActionResult Reply<T>(Result<T> result)
    {
        if (result.IsSuccess) return Ok(result.Data);
        var body = new { error = result.Error, code = result.Code };
        return result.Code switch
        {
            DeliveryErrors.NotFound => NotFound(body),
            DeliveryErrors.Forbidden => StatusCode(StatusCodes.Status403Forbidden, body),
            DeliveryErrors.NotPending or DeliveryErrors.CrossEntity or DeliveryErrors.TooMuch => Conflict(body),
            _ => BadRequest(body),
        };
    }
}
