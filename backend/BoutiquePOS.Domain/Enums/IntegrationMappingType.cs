namespace BoutiquePOS.Domain.Enums;

// Generic, extensible mapping categories so provider-specific quirks
// (tax classes, locations, fulfillment services, etc.) don't require new tables.
public enum IntegrationMappingType
{
    ProductCategory = 1,
    TaxClass = 2,
    Location = 3,
    Currency = 4
}
