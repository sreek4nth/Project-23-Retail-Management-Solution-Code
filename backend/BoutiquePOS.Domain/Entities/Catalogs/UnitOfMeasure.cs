using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Catalog;

// W1 slice 6a (NR-05): a unit such as PCS, BOX or KG. Real units and decimal places are
// customer decision DEC-06 / DEC-04; until then only test units are created.
// Named UnitOfMeasure (not Unit) to avoid a clash with MediatR.Unit.
public class UnitOfMeasure : TenantAwareEntity
{
    /// <summary>Short code, stored in capitals (for example "BOX"). Cannot change after creation.</summary>
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    /// <summary>Decimal places allowed in a quantity of this unit: 0 to 3 (stock quantities have 3 decimals).</summary>
    public int DecimalPlaces { get; set; }

    public bool IsActive { get; set; } = true;
}
