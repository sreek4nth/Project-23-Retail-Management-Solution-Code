using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Customers.Update;

// ── Command ──────────────────────────────────────────────────────────────────
public class Customer_Update_Command : IRequest<Result<Customer_Update_Response>>
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string MobileNumber { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? Address { get; set; }
}

// ── Response ─────────────────────────────────────────────────────────────────
public class Customer_Update_Response
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string MobileNumber { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? Address { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

// ── Validator ────────────────────────────────────────────────────────────────
public class Customer_Update_Validator : AbstractValidator<Customer_Update_Command>
{
    public Customer_Update_Validator()
    {
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Customer name is required.")
            .MaximumLength(200).WithMessage("Name must not exceed 200 characters.");

        RuleFor(x => x.MobileNumber)
            .NotEmpty().WithMessage("Mobile number is required.")
            .MaximumLength(20).WithMessage("Mobile number must not exceed 20 characters.");

        RuleFor(x => x.Email)
            .EmailAddress().WithMessage("Email must be a valid email address.")
            .When(x => !string.IsNullOrWhiteSpace(x.Email));

        RuleFor(x => x.Address)
            .MaximumLength(500).WithMessage("Address must not exceed 500 characters.")
            .When(x => !string.IsNullOrWhiteSpace(x.Address));
    }
}

// ── Handler ──────────────────────────────────────────────────────────────────
public class Customer_Update_Handler : IRequestHandler<Customer_Update_Command, Result<Customer_Update_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenantContext;

    public Customer_Update_Handler(IAppDbContext db, ITenantContext tenantContext)
    {
        _db = db;
        _tenantContext = tenantContext;
    }

    public async Task<Result<Customer_Update_Response>> Handle(
        Customer_Update_Command request,
        CancellationToken cancellationToken)
    {
        var customer = await _db.Customers
            .FirstOrDefaultAsync(c => c.Id == request.Id
                                   && c.TenantId == _tenantContext.TenantId,
                                 cancellationToken);

        if (customer is null)
            return Result<Customer_Update_Response>.Failure("Customer not found.");

        // Check duplicate mobile — exclude this customer
        var duplicate = await _db.Customers
            .AnyAsync(c => c.TenantId == _tenantContext.TenantId
                        && c.MobileNumber == request.MobileNumber
                        && c.Id != request.Id
                        && c.IsActive,
                      cancellationToken);

        if (duplicate)
            return Result<Customer_Update_Response>.Failure(
                "Another customer with this mobile number already exists.");

        customer.Name = request.Name.Trim();
        customer.MobileNumber = request.MobileNumber.Trim();
        customer.Email = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim();
        customer.Address = string.IsNullOrWhiteSpace(request.Address) ? null : request.Address.Trim();
        customer.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(cancellationToken);

        return Result<Customer_Update_Response>.Success(new Customer_Update_Response
        {
            Id = customer.Id,
            Name = customer.Name,
            MobileNumber = customer.MobileNumber,
            Email = customer.Email,
            Address = customer.Address,
            IsActive = customer.IsActive,
            CreatedAt = customer.CreatedAt,
            UpdatedAt = customer.UpdatedAt,
        });
    }
}
