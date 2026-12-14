// C3 DEC-06: manager PIN self-service.
// A manager (StoreManager / BoutiqueOwner / SuperAdmin) sets or rotates their own PIN.
// Cashiers cannot call this - the handler checks the current user's role.

using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.ManagerApproval.SetPin;

public class SetManagerPin_Command : IRequest<Result<SetManagerPin_Response>>
{
    /// <summary>4-6 digit numeric PIN. Will be hashed; never stored plain.</summary>
    public string Pin { get; set; } = string.Empty;
}

public class SetManagerPin_Response
{
    public Guid ManagerUserId { get; set; }
    public string ManagerName { get; set; } = string.Empty;
    public DateTime PinSetAt { get; set; }
}

public class SetManagerPin_Validator : AbstractValidator<SetManagerPin_Command>
{
    public SetManagerPin_Validator()
    {
        RuleFor(x => x.Pin)
            .NotEmpty().WithMessage("PIN is required.")
            .Matches(@"^\d{4,6}$").WithMessage("PIN must be 4 to 6 digits.");
    }
}

public class SetManagerPin_Handler : IRequestHandler<SetManagerPin_Command, Result<SetManagerPin_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ICurrentUserContext _currentUserContext;
    private readonly IPasswordHasher _passwordHasher;

    public SetManagerPin_Handler(
        IAppDbContext context,
        ICurrentUserContext currentUserContext,
        IPasswordHasher passwordHasher)
    {
        _context = context;
        _currentUserContext = currentUserContext;
        _passwordHasher = passwordHasher;
    }

    public async Task<Result<SetManagerPin_Response>> Handle(
        SetManagerPin_Command request,
        CancellationToken cancellationToken)
    {
        var userId = _currentUserContext.UserId;

        var user = await _context.Users
            .FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);

        if (user is null)
            return Result<SetManagerPin_Response>.Failure("User not found.");

        if (!user.IsActive)
            return Result<SetManagerPin_Response>.Failure("Account is inactive.");

        if (user.Role != UserRole.StoreManager
            && user.Role != UserRole.BoutiqueOwner
            && user.Role != UserRole.SuperAdmin)
        {
            return Result<SetManagerPin_Response>.Failure(
                "Only managers and owners can set a PIN.");
        }

        user.PinHash = _passwordHasher.Hash(request.Pin);
        user.PinSetAt = DateTime.UtcNow;

        await _context.SaveChangesAsync(cancellationToken);

        return Result<SetManagerPin_Response>.Success(new SetManagerPin_Response
        {
            ManagerUserId = user.Id,
            ManagerName = user.FullName,
            PinSetAt = user.PinSetAt.Value
        });
    }
}