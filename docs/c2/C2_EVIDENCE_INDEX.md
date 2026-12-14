# C2 — Evidence Index

**Phase:** Conversion Phase C2 (Standalone Local Runtime)
**Date:** 2026-11-03

## 1. Claim → Evidence Mapping

| Claim | Evidence File / Location | Type |
|-------|--------------------------|------|
| Local host starts API, DB, and UI | `Start-BoutiquePOS.ps1` (committed) | Source |
| Offline identity policy (30-day JWT) | `backend/BoutiquePOS.API/appsettings.json` (line `ExpiryMinutes`) | Source |
| Durable draft saved to PostgreSQL | `docs/c2/C2_EVIDENCE.md` (terminal output showing Draft ID and JSON payload) | Direct |
| Draft survives crash | `docs/c2/C2_EVIDENCE.md` (Step 5: "SUCCESS! Draft ... survived the crash") | Direct |
| Offline identity policy documented | `docs/c2/C2_OFFLINE_IDENTITY_POLICY.md` | Document |
| Operator recovery procedure | `docs/c2/C2_OPERATOR_START_AND_RECOVERY.md` | Document |

## 2. Evidence Files
- `docs/c2/C2_EVIDENCE.md` — Contains the raw terminal output for the crash recovery test.
- `docs/c2/C2_OFFLINE_IDENTITY_POLICY.md` — Documents the DEC-11 decision.
- `docs/c2/C2_OPERATOR_START_AND_RECOVERY.md` — Documents the start/stop/recovery flow.

## 3. Redactions
No real customer data, secrets, or tokens are included in the evidence files. The test used synthetic data (`CRASH-TEST` SKU, `owner@c0test.example`).
