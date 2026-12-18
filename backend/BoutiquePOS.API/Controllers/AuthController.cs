using BoutiquePOS.Application.Features.Auth.Login;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
    private readonly IMediator _mediator;

    public AuthController(IMediator mediator)
    {
        _mediator = mediator;
    }

    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] Auth_Login_Query query)
    {
        query.ClientIp = HttpContext.Connection.RemoteIpAddress?.ToString(); // W1 slice 8a
        var result = await _mediator.Send(query);
        if (!result.IsSuccess)
            return Unauthorized(new { error = result.Error });
        return Ok(result.Data);
    }
}