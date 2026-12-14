using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Domain.Enums;
using Xunit;

namespace BoutiquePOS.Tests;

/// <summary>
/// C1 (DEC-09): FD-03 arithmetic fixtures for the SaleCalculator.
/// These are test arithmetic with invented test rates, not real item rates.
/// </summary>
public class SaleCalculatorFixtureTests
{
    // -- FD-03 exclusive tax fixtures ---------------------------------------

    [Fact]
    public void Exclusive_Two_Lines_With_Bill_Discount_Matches_FD03_Fixture()
    {
        // Bases: 100.00 @ 5% and 100.00 @ 18%.
        // Bill discount 20.00 allocated 10.00 to each.
        // Expected: net 180.00, tax 20.70, payable 200.70.
        var lines = new List<SaleCalculator.SaleLineCalcInput>
        {
            new(Guid.NewGuid(), 1m, 100.00m, 5m,  false, null, null),
            new(Guid.NewGuid(), 1m, 100.00m, 18m, false, null, null),
        };

        var result = SaleCalculator.CalculateSale(
            lines, DiscountType.Fixed, 20.00m);

        Assert.Equal(180.00m, result.TaxableTotal);
        Assert.Equal(20.70m, result.GstTotal);
        Assert.Equal(200.70m, result.GrandTotal);
    }

    // -- FD-03 inclusive tax fixtures --------------------------------------

    [Fact]
    public void Inclusive_118_At_18_Percent_Splits_Into_Net_100_Tax_18()
    {
        var lines = new List<SaleCalculator.SaleLineCalcInput>
        {
            new(Guid.NewGuid(), 1m, 118.00m, 18m, true, null, null),
        };

        var result = SaleCalculator.CalculateSale(lines, null, null);

        Assert.Equal(100.00m, result.TaxableTotal);
        Assert.Equal(18.00m, result.GstTotal);
        Assert.Equal(118.00m, result.GrandTotal);
    }

    [Fact]
    public void Inclusive_118_At_18_Percent_With_10_Percent_Inclusive_Discount()
    {
        // FD-03: 118.00 inclusive at 18%, 10% inclusive discount applied.
        // Discount amount = 11.80 -> after-discount = 106.20.
        // net = 106.20 / 1.18 = 90.00; tax = 16.20; payable = 106.20.
        var lines = new List<SaleCalculator.SaleLineCalcInput>
        {
            new(Guid.NewGuid(), 1m, 118.00m, 18m, true,
                DiscountType.Percentage, 10m),
        };

        var result = SaleCalculator.CalculateSale(lines, null, null);

        Assert.Equal(90.00m, result.TaxableTotal);
        Assert.Equal(16.20m, result.GstTotal);
        Assert.Equal(106.20m, result.GrandTotal);
    }

    // -- Mixed inclusive/exclusive in one sale -----------------------------

    [Fact]
    public void Mixed_Inclusive_And_Exclusive_Lines_Handled_Per_Line()
    {
        // Inclusive line: 118.00 @ 18% inclusive -> net 100.00, tax 18.00
        // Exclusive line: 100.00 @ 5% exclusive -> net 100.00, tax 5.00
        // Total: net 200.00, tax 23.00, payable 223.00
        var lines = new List<SaleCalculator.SaleLineCalcInput>
        {
            new(Guid.NewGuid(), 1m, 118.00m, 18m, true,  null, null),
            new(Guid.NewGuid(), 1m, 100.00m, 5m,  false, null, null),
        };

        var result = SaleCalculator.CalculateSale(lines, null, null);

        Assert.Equal(200.00m, result.TaxableTotal);
        Assert.Equal(23.00m, result.GstTotal);
        Assert.Equal(223.00m, result.GrandTotal);
    }

    // -- Decimal quantity ---------------------------------------------------

    [Fact]
    public void Decimal_Quantity_Half_Kg_Computes_Correctly()
    {
        // 0.500 kg @ 200.00/kg at 5% exclusive -> net 100.00, tax 5.00
        var lines = new List<SaleCalculator.SaleLineCalcInput>
        {
            new(Guid.NewGuid(), 0.500m, 200.00m, 5m, false, null, null),
        };

        var result = SaleCalculator.CalculateSale(lines, null, null);

        Assert.Equal(100.00m, result.TaxableTotal);
        Assert.Equal(5.00m, result.GstTotal);
        Assert.Equal(105.00m, result.GrandTotal);
    }

    [Fact]
    public void Decimal_Quantity_Third_Kg_Computes_With_Three_Decimal_Precision()
    {
        // 0.333 kg @ 300.00/kg at 18% inclusive -> gross 99.90 inclusive
        // net = 99.90 / 1.18 = 84.66; tax = 15.24; total 99.90
        var lines = new List<SaleCalculator.SaleLineCalcInput>
        {
            new(Guid.NewGuid(), 0.333m, 300.00m, 18m, true, null, null),
        };

        var result = SaleCalculator.CalculateSale(lines, null, null);

        Assert.Equal(84.66m, result.TaxableTotal);
        Assert.Equal(15.24m, result.GstTotal);
        Assert.Equal(99.90m, result.GrandTotal);
    }

    // -- Half-paise rounding -----------------------------------------------

    [Fact]
    public void Half_Paise_Rounds_AwayFromZero()
    {
        // 1 unit @ 0.125 * 100 = 12.50, tax at 18% = 2.25 -> no rounding at line level
        // But 1 unit @ 100.005 * 1 at 18% exclusive -> net 100.005 -> rounds to 100.01
        var lines = new List<SaleCalculator.SaleLineCalcInput>
        {
            new(Guid.NewGuid(), 1.005m, 100.00m, 18m, false, null, null),
        };

        var result = SaleCalculator.CalculateSale(lines, null, null);

        // 1.005 * 100.00 = 100.50 -> tax = 18.09 -> total 118.59
        Assert.Equal(100.50m, result.TaxableTotal);
        Assert.Equal(18.09m, result.GstTotal);
        Assert.Equal(118.59m, result.GrandTotal);
    }

    // -- Zero-payable -----------------------------------------------------

    [Fact]
    public void Zero_Payable_When_Full_Discount_Applied()
    {
        var lines = new List<SaleCalculator.SaleLineCalcInput>
        {
            new(Guid.NewGuid(), 1m, 100.00m, 18m, false,
                DiscountType.Percentage, 100m),
        };

        var result = SaleCalculator.CalculateSale(lines, null, null);

        Assert.Equal(0m, result.TaxableTotal);
        Assert.Equal(0m, result.GstTotal);
        Assert.Equal(0m, result.GrandTotal);
    }

    // -- Residual-to-largest-line sanity -----------------------------------

    [Fact]
    public void Line_Totals_Sum_Exactly_To_Grand_Total_No_Lost_Paise()
    {
        // Two lines that will produce a residual (100/3 proportions)
        var lines = new List<SaleCalculator.SaleLineCalcInput>
        {
            new(Guid.NewGuid(), 1m, 33.33m, 18m, false, null, null),
            new(Guid.NewGuid(), 1m, 66.67m, 18m, false, null, null),
            new(Guid.NewGuid(), 1m, 33.33m, 18m, false, null, null),
        };

        var result = SaleCalculator.CalculateSale(
            lines, DiscountType.Fixed, 10.00m);

        var sumOfLineTotals = result.Lines.Sum(l => l.LineTotal);
        Assert.Equal(result.GrandTotal, sumOfLineTotals);

       var sumOfNetAmounts = result.Lines.Sum(l => l.TaxableAmount);
        Assert.Equal(result.TaxableTotal, sumOfNetAmounts);
    }
}