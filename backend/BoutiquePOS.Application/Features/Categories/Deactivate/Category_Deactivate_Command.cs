using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.Categories.Deactivate;

public class Category_Deactivate_Command : IRequest<Result<bool>>
{
    public Guid Id { get; set; }
}
