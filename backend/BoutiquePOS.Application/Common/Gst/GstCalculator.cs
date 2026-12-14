using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Application.Common.Gst;

public static class GstCalculator
{
    public static GstLineResult Calculate(
        decimal taxableAmount,
        decimal gstRatePercent,
        GstType gstType)
    {
        var gstAmount = taxableAmount * (gstRatePercent / 100m);

        if (gstType == GstType.Intrastate)
        {
            var half = gstAmount / 2m;
            return new GstLineResult
            {
                GstRatePercent = gstRatePercent,
                CgstRate       = gstRatePercent / 2m,
                CgstAmount     = Math.Round(half, 2),
                SgstRate       = gstRatePercent / 2m,
                SgstAmount     = Math.Round(half, 2),
                IgstRate       = 0m,
                IgstAmount     = 0m,
                TotalGstAmount = Math.Round(gstAmount, 2),
            };
        }

        return new GstLineResult
        {
            GstRatePercent = gstRatePercent,
            CgstRate       = 0m,  CgstAmount = 0m,
            SgstRate       = 0m,  SgstAmount = 0m,
            IgstRate       = gstRatePercent,
            IgstAmount     = Math.Round(gstAmount, 2),
            TotalGstAmount = Math.Round(gstAmount, 2),
        };
    }
}

public class GstLineResult
{
    public decimal GstRatePercent { get; set; }
    public decimal CgstRate       { get; set; }
    public decimal CgstAmount     { get; set; }
    public decimal SgstRate       { get; set; }
    public decimal SgstAmount     { get; set; }
    public decimal IgstRate       { get; set; }
    public decimal IgstAmount     { get; set; }
    public decimal TotalGstAmount { get; set; }
}