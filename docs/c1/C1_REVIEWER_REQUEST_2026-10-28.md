# C1 Reviewer Request

Date: 2026-10-28
Branch: phase-c1-transaction-core
From: Aliya Rasheed
Status: Awaiting reviewer decisions. Options are listed; no option is chosen here.

## Decisions needed

1. Duplicate variant lines: (A) reject with a clear 400, or (B) merge quantities. Evidence: C1_VAL_CORE_DUPLICATE_LINE_EVIDENCE.md.
2. Sale audit row: (A) none, (B) inside the sale transaction, or (C) after commit, best effort. Evidence: C1_TRANSACTION_BOUNDARIES.md.
3. ADR acceptance: ADR-002 (idempotency), ADR-003 (numbering/financial year), ADR-004 (money precision), ADR-005 (snapshots), ADR-009 (transaction boundary). Implementations and evidence now exist for 002, 005 and 009; 003 and 004 have none.
4. Financial-year rule and rounding policy (ADR-003/004 depend on them).
5. DEC-03 (target runtime, proposed .NET 10), DEC-07 (document series), DEC-09 (inclusive tax, decimal quantity).
6. Committed secrets (D-SEC-1 to D-SEC-3): rotation, and whether git history must be rewritten.

## Also needed

- The C0 handover (entry gate), or confirmation of where it is.
- Scope of VAL-SEC-02 (approvals), which may depend on later-phase features.

## Status today

- Automated snapshot tests: 4 InMemory + 1 opt-in Postgres test (boutiquepos_c1, rollback-only, no leftover rows).
- VAL-CORE-05: exclusive fixture passes; inclusive fixtures Blocked on DEC-09.
- Default suite: see latest run (expected 9 passed, 0 failed, 2 skipped).
- See C1_DEFECT_REGISTER.md for findings.
