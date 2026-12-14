using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.Categories.GetById;

public class Category_GetById_Query : IRequest<Result<Category_GetById_Response>>
{
    public Guid Id { get; set; }
}
