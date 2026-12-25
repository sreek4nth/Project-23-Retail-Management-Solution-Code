# W6 release gate list

Source: Set 04 08_Release_Readiness_Checklist, W6 feeder (W6-03, W6-04, W6-05), gap register.
Status on 2026-12-25 (main after W6-2 = `fdb8e2f`). A gate is closed only with independently checked
actual evidence and the named approval. An implemented correction alone does not close a gap.

Status words: `OPEN` (work or evidence still needed), `PARTIAL` (some evidence exists, not complete),
`BLOCKED` (waits on a named external dependency), `NOT_VERIFIED` (not checked yet).

| # | Gate | Status | Evidence so far | What is still needed / blocker | Owner |
|---|---|---|---|---|---|
| G-01 | Approved AT-01..AT-10 | OPEN | Automated component evidence per CI run (`at-component.md`, W6-4); rehearsal sheet `Acceptance_W6-4.md` | Approved owner/accountant samples, integrated run, witness, signed disposition. AT-10 needs the customer representative. | Sreekanth; customer |
| G-02 | Role journeys and usability (UX-07/08) | OPEN | Server-side refusal tests (W6-0a, W6-0b); journey list in `Acceptance_W6-4.md` | Synthetic journeys at end-of-W6 manual checks; operator witnesses; keyboard / narrow window results. | Sreekanth; customer |
| G-03 | Source-linked baseline and tested revision | PARTIAL | Each merge has a green CI run on its exact SHA with test and Repomix evidence | Choose the release candidate SHA; the deployed build must equal the tested SHA. | Sreekanth |
| G-04 | Approved retained limitations | OPEN | Limitations listed in the gap register | Customer and Product Owner approval of each retained limitation. | Product Lead |
| G-05 | Migration and opening balances reconciled | PARTIAL | Opening import tool with preview, hash and replay (W6-1a, W6-1b), synthetic tests | Real Xenia export and columns (DEC-10); reconciled totals signed by the accountant. | Sreekanth; Nandu's CA |
| G-06 | Restore and operational contingency | PARTIAL | Backup/restore scripts, scheduled task, warning, runbook (W6-2) | Laptop rehearsal (end-of-W6 check); backup policy and off-machine storage (DEC-10, GAP-W5.1-003). Not a production backup service. | Sreekanth; customer |
| G-07 | Security and finance blockers | PARTIAL | Corrections merged: F-79 / F-48 / Stock Entry key (W6-0a), shop scope (W6-0b), F-84 entity identity | Independent verification of GAP-W6-001..004 and GAP-W5-001; DEC-01 for cross-entity. | Reviewer |
| G-08 | Physical printer and manual sharing | BLOCKED | Print preview and numbered copies only (W5) | Actual printer, paper and alignment (GAP-W5-003, GAP-W5.1-001); sharing demo. | Product Lead with Sahir and customer |
| G-09 | Scanner burst accuracy and fallback | BLOCKED | Scanner test page and device profiles (W5.1, software only) | Actual Nandu scanner (GAP-W5.1-001). | Product Lead |
| G-10 | Representative performance | OPEN | W6-3 scripts and proposed targets (not approved) | Laptop run results; customer approval of targets (GAP-W5-002, GAP-W5.1-002). | Sreekanth; customer |
| G-11 | GST / e-invoice / e-way bill applicability | BLOCKED | Invoice shows each entity's own GSTIN (F-84) | Owner and accountant decision (W6-05). Missing required statutory capability blocks the affected live invoicing. | Customer; Nandu's CA |
| G-12 | Merchant QR and tender distinctions | OPEN | UPI QR display and separate tender recording (W5); no payment confirmation | Approved merchant/QR details. | Customer |
| G-13 | Supplier templates and OCR samples | BLOCKED | Review workspace, duplicate/retry proof, local OCR (W3); external AI disabled | Actual supplier documents. | Customer |
| G-14 | Admin scoping, privileged access, redacted export | PARTIAL | Admin centre, redacted diagnostics, support access (W1, W5) | Privileged MFA / access restrictions: NOT_VERIFIED. | Sreekanth |
| G-15 | Training, support owner, rollback, first-day config | OPEN | Runbooks for backup/restore and performance | Training and named support owner (W7); pinned first-day configuration. | Product Lead |
| G-16 | Approvals: customer, accountant, Product Owner | OPEN | — | Signed release readiness. | Customer; Product Owner |

No production deployment, live customer data, commercial transaction, automated payout, WhatsApp API or paid AI
is authorized by this list.
