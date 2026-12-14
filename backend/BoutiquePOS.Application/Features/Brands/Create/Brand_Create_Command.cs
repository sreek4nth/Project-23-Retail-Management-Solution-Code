using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.Brands.Create;

public class Brand_Create_Command : IRequest<Result<Brand_Create_Response>>
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
}
