using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.Categories.GetAll;

public class Category_GetAll_Query : IRequest<Result<List<Category_GetAll_Response>>>
{
    public bool? IsActive { get; set; } = true;
}
