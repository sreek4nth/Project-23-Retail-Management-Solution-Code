# C4 identified-gap analysis

Created 10 Dec 2026 as required by the maintainer decision *C4 - Final Development Closure, Known-Gap Acceptance and Baseline Handover*.
This folder must accompany the source whenever the product is reused or extended. **Recording a gap does not authorise its implementation.**

## Files

| File | Contents |
|---|---|
| `GAP_REGISTER.csv` | **Authoritative current register** - one row per gap, all required fields |
| `FINANCIAL_AND_TRANSACTIONAL_GAPS.md` | Section A |
| `FUNCTIONAL_GAPS.md` | Section B (functional) |
| `UI_UX_GAPS.md` | Section B (UI/UX) and display findings |
| `SECURITY_GAPS.md` | Section C |
| `ARCHITECTURE_GAPS.md` | Section D |
| `VALIDATION_AND_EVIDENCE_GAPS.md` | Section E |
| `DEFERRED_CAPABILITIES.md` | Section F and deferred scope |

## Status classifications

| Status | Count |
|---|---|
| Accepted known limitation | 23 |
| Deferred capability | 13 |
| Financial release blocker | 3 |
| Fixed and verified | 23 |
| Future architectural improvement | 3 |
| Open - pending maintainer disposition | 5 |
| Pending mandatory validation | 3 |
| Security release blocker | 2 |

## Release-blocking items (financial / security)

| ID | Title |
|---|---|
| G-19 | Supplier overpayment accepted; no payment reversal or advance management |
| G-20 | Collection allocation treats CollectionReversal rows as new charges |
| SEC-3 | Credential history exposure |
| SEC-4 | Database backup with real data in Git history |
| VAL-TRADE-06-R | Collection-reversal allocation residual risk |

These keep their release-blocking status until resolved or a documented scoped acceptance decision is made. They are not reclassified as enhancements.

## Sources consolidated

- `docs/c4/C4_GAP_ANALYSIS_REGISTER.md` (historical register, preserved unchanged as the record of how each item was found and handled)
- `docs/c4/C4_DEFECT_REGISTER.md` outstanding follow-ups; `docs/c1/C1_DEFECT_REGISTER.md` inherited items (re-checked in source 10 Dec 2026)
- Senior architecture review (10 Dec 2026)
- Maintainer decision (10 Dec 2026), sections A-F
- C4 final run log `docs/c4/C4_FINAL_RUN_LOG.md`

## Field definitions

GapID, Title, Category, Status, Severity (High/Medium/Low), Priority (P1 highest - P4), Description, AffectedFunctionality, SourceOfIdentification, RequirementOrADRRef, Scope (original scope vs additional product evolution), BusinessImpact, TechnicalImpact, Evidence, WorkaroundOrRestriction, RecommendedCorrection, Owner, Disposition, DeploymentApplicability (standalone / cloud / hybrid), FuturePhaseOrGate.

## Repository state at creation

- Shared repository history has **not** been rewritten (maintainer instruction). C0-C3 were additionally pushed on 10 Dec 2026 as cleaned branch copies (code and design documents only; build output, discussion documents, backups and secret values removed).
- Secret values are never recorded in this folder.
