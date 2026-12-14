using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Auth.Login;

public class Auth_Login_Handler : IRequestHandler<Auth_Login_Query, Result<Auth_Login_Response>>
{
    private const int MaxFailedAttempts = 5;
    private const int LockoutMinutes = 15;

    private readonly IAppDbContext _context;
    private readonly IJwtService _jwtService;
    private readonly IPasswordHasher _passwordHasher;

    public Auth_Login_Handler(IAppDbContext context, IJwtService jwtService, IPasswordHasher passwordHasher)
    {
        _context = context;
        _jwtService = jwtService;
        _passwordHasher = passwordHasher;
    }

    public async Task<Result<Auth_Login_Response>> Handle(Auth_Login_Query request, CancellationToken cancellationToken)
    {
        var tenant = await _context.Tenants
            .FirstOrDefaultAsync(t => t.Slug == request.TenantSlug && t.IsActive, cancellationToken);

        if (tenant == null)
            return Result<Auth_Login_Response>.Failure("Tenant not found.");

        var user = await _context.Users
            .FirstOrDefaultAsync(u => u.Email == request.Email && u.TenantId == tenant.Id && u.IsActive, cancellationToken);

        if (user == null)
            return Result<Auth_Login_Response>.Failure("Invalid email or password.");

        // C2: Check lockout BEFORE password verify
        if (user.LockedUntil.HasValue && user.LockedUntil.Value > DateTime.UtcNow)
        {
            var remaining = (int)Math.Ceiling((user.LockedUntil.Value - DateTime.UtcNow).TotalMinutes);
            return Result<Auth_Login_Response>.Failure(
                $"Account is locked due to repeated failed attempts. Try again in {remaining} minute(s).");
        }

        if (!_passwordHasher.Verify(request.Password, user.PasswordHash))
        {
            // C2: Increment failed attempt counter and lock if threshold reached
            user.FailedLoginCount += 1;
            if (user.FailedLoginCount >= MaxFailedAttempts)
            {
                user.LockedUntil = DateTime.UtcNow.AddMinutes(LockoutMinutes);
                user.FailedLoginCount = 0;
            }
            await _context.SaveChangesAsync(cancellationToken);
            return Result<Auth_Login_Response>.Failure("Invalid email or password.");
        }

        // C2: Successful login ? reset lockout counters
        if (user.FailedLoginCount > 0 || user.LockedUntil.HasValue)
        {
            user.FailedLoginCount = 0;
            user.LockedUntil = null;
            await _context.SaveChangesAsync(cancellationToken);
        }

        var token = _jwtService.GenerateToken(user.Id, user.Email, user.Role.ToString(), tenant.Id);

        return Result<Auth_Login_Response>.Success(new Auth_Login_Response
        {
            UserId = user.Id,
            Email = user.Email,
            FullName = user.FullName,
            Token = token,
            Role = user.Role.ToString()
        });
    }
}
