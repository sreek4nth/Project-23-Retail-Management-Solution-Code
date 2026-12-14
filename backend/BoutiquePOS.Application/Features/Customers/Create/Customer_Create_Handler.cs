using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Customers.Create;

// ── Command ──────────────────────────────────────────────────────────────────
public class Customer_Create_Command : IRequest<Result<Customer_Create_Response>>
{
    public string Name { get; set; } = string.Empty;
    public string MobileNumber { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? Address { get; set; }
}

// ── Response ─────────────────────────────────────────────────────────────────
public class Customer_Create_Response
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string MobileNumber { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? Address { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
}

// ── Validator ────────────────────────────────────────────────────────────────
public class Customer_Create_Validator : AbstractValidator<Customer_Create_Command>
{
    public Customer_Create_Validator()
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
public class Customer_Create_Handler : IRequestHandler<Customer_Create_Command, Result<Customer_Create_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenantContext;

    public Customer_Create_Handler(IAppDbContext db, ITenantContext tenantContext)
    {
        _db = db;
        _tenantContext = tenantContext;
    }

    public async Task<Result<Customer_Create_Response>> Handle(
        Customer_Create_Command request,
        CancellationToken cancellationToken)
    {
        // Check for duplicate mobile number within tenant
        var duplicate = await _db.Customers
            .AnyAsync(c => c.TenantId == _tenantContext.TenantId
                        && c.MobileNumber == request.MobileNumber
                        && c.IsActive,
                      cancellationToken);

        if (duplicate)
            return Result<Customer_Create_Response>.Failure(
                "A customer with this mobile number already exists.");

        var customer = new Domain.Entities.Customer.Customer
        {
            Id = Guid.NewGuid(),
            TenantId = _tenantContext.TenantId,
            Name = request.Name.Trim(),
            MobileNumber = request.MobileNumber.Trim(),
            Email = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim(),
            Address = string.IsNullOrWhiteSpace(request.Address) ? null : request.Address.Trim(),
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
        };

        _db.Customers.Add(customer);
        await _db.SaveChangesAsync(cancellationToken);

        return Result<Customer_Create_Response>.Success(new Customer_Create_Response
        {
            Id = customer.Id,
            Name = customer.Name,
            MobileNumber = customer.MobileNumber,
            Email = customer.Email,
            Address = customer.Address,
            IsActive = customer.IsActive,
            CreatedAt = customer.CreatedAt,
        });
    }
}
