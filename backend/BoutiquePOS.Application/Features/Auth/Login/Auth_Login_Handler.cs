using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.Organization;
using BoutiquePOS.Domain.Enums;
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

    // W1 slice 8a (CTL-15/OPS-14): every login attempt for a known company is written to its audit log,
    // so the Owner sees failures, lockouts and logins. The password is never recorded. An unknown company
    // slug has no audit log to write to, so it is not recorded.
    private void LogEvent(Guid tenantId, BoutiquePOS.Domain.Entities.User? user, AuditAction action, string description, string? ip) =>
        _context.AuditLogs.Add(new BoutiquePOS.Domain.Entities.Audit.AuditLog
        {
            TenantId = tenantId,
            UserId = user?.Id ?? Guid.Empty,
            UserRole = user?.Role.ToString() ?? string.Empty,
            Action = action,
            EntityType = "User",
            EntityId = user?.Id,
            Description = description,
            OccurredAt = DateTime.UtcNow,
            IpAddress = ip,
        });

    public async Task<Result<Auth_Login_Response>> Handle(Auth_Login_Query request, CancellationToken cancellationToken)
    {
        var tenant = await _context.Tenants
            .FirstOrDefaultAsync(t => t.Slug == request.TenantSlug && t.IsActive, cancellationToken);

        if (tenant == null)
            return Result<Auth_Login_Response>.Failure("Tenant not found.");

        var user = await _context.Users
            .FirstOrDefaultAsync(u => u.Email == request.Email && u.TenantId == tenant.Id && u.IsActive, cancellationToken);

        if (user == null)
        {
            LogEvent(tenant.Id, null, AuditAction.LoginFailed,
                $"Login failed for {Shorten(request.Email)}: no active account with this email.", request.ClientIp);
            await _context.SaveChangesAsync(cancellationToken);
            return Result<Auth_Login_Response>.Failure("Invalid email or password.");
        }

        // C2: Check lockout BEFORE password verify
        if (user.LockedUntil.HasValue && user.LockedUntil.Value > DateTime.UtcNow)
        {
            var remaining = (int)Math.Ceiling((user.LockedUntil.Value - DateTime.UtcNow).TotalMinutes);
            LogEvent(tenant.Id, user, AuditAction.LoginRefusedLocked,
                $"Login refused for {user.Email}: account locked for {remaining} more minute(s).", request.ClientIp);
            await _context.SaveChangesAsync(cancellationToken);
            return Result<Auth_Login_Response>.Failure(
                $"Account is locked due to repeated failed attempts. Try again in {remaining} minute(s).");
        }

        if (!_passwordHasher.Verify(request.Password, user.PasswordHash))
        {
            // C2: Increment failed attempt counter and lock if threshold reached
            user.FailedLoginCount += 1;
            LogEvent(tenant.Id, user, AuditAction.LoginFailed,
                $"Login failed for {user.Email}: wrong password (attempt {user.FailedLoginCount} of {MaxFailedAttempts}).", request.ClientIp);
            if (user.FailedLoginCount >= MaxFailedAttempts)
            {
                user.LockedUntil = DateTime.UtcNow.AddMinutes(LockoutMinutes);
                user.FailedLoginCount = 0;
                LogEvent(tenant.Id, user, AuditAction.AccountLocked,
                    $"Account {user.Email} locked for {LockoutMinutes} minutes after {MaxFailedAttempts} wrong passwords.", request.ClientIp);
            }
            await _context.SaveChangesAsync(cancellationToken);
            return Result<Auth_Login_Response>.Failure("Invalid email or password.");
        }

        // W1 slice 8b: a support account may log in only during an open Owner-given grant.
        // Checked after the password, so the answer does not tell a stranger which emails are support accounts.
        if (user.IsSupportAccount
            && !await SupportAccessRules.HasOpenGrantAsync(_context, tenant.Id, user.Id, DateTime.UtcNow, cancellationToken))
        {
            LogEvent(tenant.Id, user, AuditAction.SupportAccessRefused,
                $"Login refused for support account {user.Email}: no open support access.", request.ClientIp);
            await _context.SaveChangesAsync(cancellationToken);
            return Result<Auth_Login_Response>.Failure("Support access is not open for this account. Ask the owner.");
        }

        // C2: Successful login ? reset lockout counters
        if (user.FailedLoginCount > 0 || user.LockedUntil.HasValue)
        {
            user.FailedLoginCount = 0;
            user.LockedUntil = null;
        }
        LogEvent(tenant.Id, user, AuditAction.UserLoggedIn, $"{user.Email} logged in.", request.ClientIp);
        await _context.SaveChangesAsync(cancellationToken);

        // W6-0a (GAP-W6-002): the token carries the session version read with the user.
        var token = _jwtService.GenerateToken(user.Id, user.Email, user.Role.ToString(), tenant.Id, user.IsSupportAccount, user.SessionVersion);

        return Result<Auth_Login_Response>.Success(new Auth_Login_Response
        {
            UserId = user.Id,
            Email = user.Email,
            FullName = user.FullName,
            Token = token,
            Role = user.Role.ToString()
        });
    }

    // An attempted email is kept short in the log (it was typed by an unknown person).
    private static string Shorten(string? email)
    {
        var e = (email ?? string.Empty).Trim();
        return e.Length <= 100 ? e : e[..100] + "...";
    }
}
