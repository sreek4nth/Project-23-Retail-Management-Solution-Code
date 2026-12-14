# C1 Validation: immutable sale snapshots (ADR-005, proposed) evidence

Date: 2026-10-26. Database: `boutiquepos_c1`. API: `http://localhost:5210`. Test data is synthetic. ADR-005 remains PROPOSED and requires reviewer acceptance; implementation and test evidence do not constitute approval.

## Design as implemented

- When a sale is posted, each sale item stores product name, product code, SKU, HSN code, size and color in nullable snapshot columns.
- The invoice stores the snapshot capture timestamp and nullable customer name, mobile and address fields.
- `GetSaleById` reads the stored snapshot values rather than resolving historical product descriptions from current product masters.
- If a product name or SKU snapshot is absent, the response uses `Snapshot unavailable`. Snapshot fields are not reconstructed from current master records.
- Migration `20261026103814_C1_SaleSnapshots` adds ten nullable columns: six to `sale_items` and four to `invoices`. Its `Down()` method drops only those columns.

## Results (observed)

| # | Scenario | Result |
|---|---|---|
| 1 | Retrieve synthetic invoice `INV-000039` before product rename | API returned product name `Test D Shirt`, SKU `TD-001-M`, product code `TD-001`, size `M`, color `Blue`; `snapshotAvailable` was `true`. |
| 2 | Rename the associated product to `Snapshot Rename Test` and retrieve the same invoice | API continued returning the original snapshot name `Test D Shirt` and SKU `TD-001-M`; `snapshotAvailable` remained `true`. |
| 3 | Restore the product master name | Guarded update affected one row; subsequent database read confirmed `Test D Shirt` and product code `TD-001` were restored. |
| 4 | Build solution | `dotnet build .\backend\BoutiquePOS.sln`: succeeded, 0 warnings and 0 errors. |
| 5 | Automated tests | `dotnet test .\backend\BoutiquePOS.Tests\BoutiquePOS.Tests.csproj --no-build`: 5 passed, 0 failed, 0 skipped. |
| 6 | Whitespace check | `git diff --check` reported no whitespace errors. Git emitted line-ending warnings for four modified source files. |

## What this shows

- The tested historical sale item keeps its original product description after the associated product master is renamed.
- Snapshot columns are nullable, so the migration does not require existing invoices and sale items to be populated from current master data.
- The API retrieval path uses stored item and customer snapshot fields rather than joining current product details for historical line descriptions.

## Limits (not tested or not proven)

- The product-rename check was one synthetic sale and one product; it is not a broad regression or concurrency test.
- The legacy invoice response for records without snapshots was not directly verified through the API in this run. The handler maps missing product name and SKU snapshots to `Snapshot unavailable`; the customer snapshot fields remain nullable.
- Customer-profile rename behavior was not directly tested.
- Product code, HSN code, size and color were captured in code, but each field was not independently changed and regression-tested.
- The change adds descriptive product and customer snapshots. It does not establish a separate snapshot for every tax or rounding policy.
- Existing monetary values are retained on the sale and sale-item records; this run did not independently test historical tax, price or rounding behavior.
- The five automated tests passed, but the output does not establish that a dedicated snapshot regression test exists in the automated suite.
- The EF Core migration was applied to the local `boutiquepos_c1` database. This evidence does not establish deployment or migration status in any other environment.
- ADR-005 remains PROPOSED pending reviewer acceptance.

## Test fixture

- Invoice: `INV-000039`
- Sale ID: `07a1fc64-b657-43e7-8ba7-5910259e5439`
- Product ID: `e053dfe8-8e2b-4e34-a0b4-2710fda1ea7f`
- Variant ID: `aa450d9f-336d-438e-9e2c-5bbc465c0815`
- Tenant ID: `8296cea4-8436-4989-965b-31364d54f937`
- SKU: `TD-001-M`
