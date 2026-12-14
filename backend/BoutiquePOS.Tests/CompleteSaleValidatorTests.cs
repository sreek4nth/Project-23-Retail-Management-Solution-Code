using BoutiquePOS.Application.Features.Billing.CompleteSale;
using BoutiquePOS.Domain.Enums;
using Xunit;

namespace BoutiquePOS.Tests;

public class CompleteSaleValidatorTests
{
    private readonly CompleteSale_Validator _validator = new();

    [Fact]
    public void Validate_DuplicateVariantLines_FailsWithCleanMessage()
    {
        var variantId = Guid.NewGuid();
        var command = new CompleteSale_Command
        {
            OperationKey = "test-key-duplicate", // Mandatory key
            Items = new List<CompleteSaleLineInput>
            {
                new() { ProductVariantId = variantId, Quantity = 1 },
                new() { ProductVariantId = variantId, Quantity = 2 }
            },
            Payments = new List<CompleteSalePaymentInput>
            {
                new() { PaymentMode = PaymentMode.Cash, Amount = 100 }
            }
        };

        var result = _validator.Validate(command);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.ErrorMessage == "Duplicate product variant lines in a sale are not permitted.");
    }

    [Fact]
    public void Validate_DistinctVariantLines_Passes()
    {
        var command = new CompleteSale_Command
        {
            OperationKey = "test-key-distinct", // Mandatory key
            Items = new List<CompleteSaleLineInput>
            {
                new() { ProductVariantId = Guid.NewGuid(), Quantity = 1 },
                new() { ProductVariantId = Guid.NewGuid(), Quantity = 2 }
            },
            Payments = new List<CompleteSalePaymentInput>
            {
                new() { PaymentMode = PaymentMode.Cash, Amount = 100 }
            }
        };

        var result = _validator.Validate(command);

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void Validate_ZeroOrNegativeQuantity_Fails()
    {
        var command = new CompleteSale_Command
        {
            OperationKey = "test-key-invalid-qty", // Mandatory key
            Items = new List<CompleteSaleLineInput>
            {
                new() { ProductVariantId = Guid.NewGuid(), Quantity = 0 },
                new() { ProductVariantId = Guid.NewGuid(), Quantity = -1 }
            },
            Payments = new List<CompleteSalePaymentInput>
            {
                new() { PaymentMode = PaymentMode.Cash, Amount = 100 }
            }
        };

        var result = _validator.Validate(command);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.ErrorMessage == "Quantity must be greater than zero.");
    }
}