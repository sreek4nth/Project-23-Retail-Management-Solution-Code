# C1 Reviewer Decisions Needed

Date: 2026-10-26
Branch: phase-c1-transaction-core (code commit 6cbe75b)
Status: Open. Each decision is for the reviewer. Suggestions below are not decisions.

## 1. Duplicate variant lines in one sale

**Problem:** A sale that lists the same variant twice fails with HTTP 500 (ArgumentException: same key already added). No partial document is created, but the cashier gets a generic error.

**Evidence:** C1_VAL_CORE_DUPLICATE_LINE_EVIDENCE.md.

| Option | Effect |
|---|---|
| A. Reject with a clear 400 | The message names the repeated variant. The line list is never changed silently. Smallest code change. |
| B. Merge into one line | Quantities are summed. Friendlier for scanners, but the stored sale differs from the request. |

**Suggestion:** A for C1, because it changes no financial data silently. Merging can be added later in the client.

## 2. Audit row for a completed sale

**Problem:** No Billing code writes an audit row. AuditLogService saves the shared context and swallows its own failures, so it cannot safely join the sale transaction as it is.

**Evidence:** C1_TRANSACTION_BOUNDARIES.md sections 5 and 11.

| Option | Effect |
|---|---|
| A. No sale audit (today) | No change. Sales leave no audit trail. |
| B. Audit row inside the sale transaction | Sale and audit commit or roll back together. An audit failure fails the sale. Needs AuditLogService changes. |
| C. Audit after commit, best effort | The sale is never blocked, but an audit row can be missing. |

**Suggestion:** B, matching the proposal in ADR-009.

## 3. ADR acceptance

Accept or amend ADR-002, ADR-003, ADR-004, ADR-005 and ADR-009 (docs/c1/C1_MIGRATION_AND_RUNTIME_ADR.md). Only ADR-009 has an implementation and evidence so far (Task 3). The others describe later tasks and have none.

## 4. Financial year rule and rounding policy

Both are listed as reviewer actions in the ADR document and are still unanswered. ADR-003 (document series) and ADR-004 (money precision) are expected to depend on them.

## 5. Optional: error codes for sale failures

Unhandled errors already return JSON with an error field. Sale failures such as insufficient stock are free text without a code. Adding codes is optional for C1.
