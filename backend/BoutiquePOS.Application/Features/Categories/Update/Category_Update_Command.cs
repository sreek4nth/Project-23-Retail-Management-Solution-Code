using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.Categories.Update;

public class Category_Update_Command : IRequest<Result<Category_Update_Response>>
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
}
