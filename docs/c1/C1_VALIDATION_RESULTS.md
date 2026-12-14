
## Final Review Corrections (C1 Closure)

All final corrections from the maintainer's review have been implemented and verified.

### 1. Inclusive-Tax Configuration
- `Product.IsTaxInclusive` is now exposed in the Create/Update API contracts and the `ProductForm` UI (checkbox: "Selling price includes GST").
- The flag flows through the Search API to the cashier cart and is correctly snapshotted at posting time (`SaleItem.TaxInclusiveSnapshot`).

### 2. Quantity Precision
- `CompleteSale_Validator` now explicitly rejects quantities with more than 3 decimal places (`.Must(q => decimal.Round(q, 3) == q)`).
- Database schema migrations apply `numeric(18,3)` to all quantity columns.

### 3. .NET 10 Package Alignment
- All `Microsoft.Extensions.Caching.Memory` and EF Core packages have been explicitly upgraded to `10.0.14` across Domain, Application, Infrastructure, and Tests.
- Clean restore and build verified.

### 4. Concurrency Test Dependencies
- `Dcore2ConcurrencyTests.cs` now creates dependencies using each handler's own transactional `DbContext`.
- The test verifies exactly 1 sale, 1 invoice, 1 payment, 1 stock deduction, and 1 audit event under concurrent requests with the same idempotency key.

### 5. Migration and Retry Safety
- `OperationKey` (Idempotency-Key) is now strictly mandatory for all financial posting in `CompleteSale_Validator`.
- The frontend `salesService.ts` generates a `crypto.randomUUID()` key and retains it on network timeouts for safe retry/recovery after browser reloads.
- Migration preserves old sequence rows.

**Final Test Suite:** 30 Passed / 0 Failed / 0 Skipped.
