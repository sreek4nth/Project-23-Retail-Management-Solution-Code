using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Features.Billing.ProductSearch;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/product-search")]
[Authorize]
public class ProductSearchController : ControllerBase
{
    private readonly IMediator _mediator;

    public ProductSearchController(IMediator mediator)
    {
        _mediator = mediator;
    }

    /// <summary>
    /// Searches active, sellable product variants for the POS billing screen.
    /// </summary>
    [HttpGet]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> Search(
        [FromQuery] string? searchTerm,
        [FromQuery] Guid? categoryId,
        [FromQuery] bool exact,
        CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(new SearchSellableProducts_Query
        {
            SearchTerm = searchTerm,
            CategoryId = categoryId,
            ExactCode = exact
        }, cancellationToken);

        return Ok(result.Data);
    }
}