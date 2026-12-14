using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Enums;
using MediatR;

namespace BoutiquePOS.Application.Features.Suppliers.Update;

public class Supplier_Update_Command : IRequest<Result<Supplier_Update_Response>>
{
    // Resolved from route — set by controller before sending to mediator
    public Guid SupplierId { get; set; }

    // Master
    public string Name { get; set; } = string.Empty;
    public bool IsPreferred { get; set; }
    public SupplierType SupplierType { get; set; }
    public string? Remarks { get; set; }

    // Contact
    public string? ContactPersonName { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Gstin { get; set; }
    public string? AddressLine1 { get; set; }
    public string? City { get; set; }
    public string? State { get; set; }
    public string? Pincode { get; set; }
    public PaymentTerms? PaymentTerms { get; set; }
}