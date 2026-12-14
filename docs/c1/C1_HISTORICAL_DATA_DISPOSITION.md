# C1 Historical Data Disposition

Phase: C1, Trusted Financial and Security Core
Branch: phase-c1-transaction-core
Status: Designed. No inventory has been run yet, so there are no findings in this document.

## 1. Purpose

Say how financial records created before C1 are treated when C1 adds snapshots,
numbering rules, decimal quantities and operation keys. Required by the C1 phase
post, section 13.

## 2. Principles (from the C1 post, sections 8, 9 and 10)

- Keep posted financial records, their identities and audit history. Never delete them.
- Never recalculate or reconstruct an old document from current master data.
- A failed or impossible conversion is recorded and quarantined, not hidden.
- New snapshot columns on old rows mean "unavailable", not a guess.
- Migration history is preserved. No database reset.

## 3. Inventory to run before writing migrations

Status of every item: not run.

| # | Check | Why |
|---|---|---|
| 1 | Count invoices and sale items per tenant | Size of the historical set |
| 2 | Duplicate invoice numbers within a tenant | Needed before adding a uniqueness guard |
| 3 | Gaps in invoice number sequences | Records the effect of the old two-commit numbering |
| 4 | Invoices with no sale items, or sale items with no invoice | Incomplete documents |
| 5 | Sales with no audit row | Effect of the swallowed audit failure |
| 6 | Quantities that are not whole numbers or are zero or negative | Impact on the int to decimal(18,3) change |
| 7 | Rows with a missing or empty tenant | Tenant scope problems |
| 8 | Totals that do not match their line items | Arithmetic anomalies |

Record the exact query and the result count for each check, with the database
name and date.

## 4. Disposition rules (proposed, pending review)

| Situation | Treatment |
|---|---|
| Clean historical invoice | Keep unchanged. Snapshot columns stay empty and the display shows "snapshot unavailable". |
| Duplicate invoice number | Do not renumber. Record it and decide how the uniqueness guard applies (for example, apply it only to new rows). |
| Number gap | Keep as is and list it. Do not fill gaps. |
| Incomplete document (no items, or items without an invoice) | Quarantine: flag it for review. Do not delete. |
| Sale with no audit row | Record it in the defect register. Do not invent an audit row. |
| Quantity that cannot convert cleanly | Quarantine. Do not round silently. |
| Totals that do not match the lines | Keep the stored totals and flag the row. Do not recompute. |

## 5. Evidence required

- The inventory query results, with counts, from a disposable copy of the data.
- The row counts before and after migration, which must match.
- The list of quarantined or flagged rows, with a reason for each.

## 6. Open items

- Run the inventory on synthetic or retained C0 test data. Never run it on a real customer database.
- Reviewer to accept the disposition rules in section 4.
- Decide how the uniqueness guard treats historical duplicates.