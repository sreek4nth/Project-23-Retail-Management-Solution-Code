using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.Categories.Create;

public class Category_Create_Command : IRequest<Result<Category_Create_Response>>
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
}
