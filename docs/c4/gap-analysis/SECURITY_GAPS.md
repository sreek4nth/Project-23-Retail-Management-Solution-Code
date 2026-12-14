# Security gaps

Section C of the maintainer decision, plus inherited C1 items re-checked in source on 10 Dec 2026. No secret values are recorded in this folder.

Entries: 7. Authoritative register: `GAP_REGISTER.csv` (same IDs).

## SEC-3 - Credential history exposure

- **Status:** Security release blocker  |  **Severity:** High  |  **Priority:** P1  |  **Scope:** Original scope
- **Description:** Current tracked configuration (backend/BoutiquePOS.API/appsettings.json) holds placeholder text for the database password and JWT secret; real values are in dotnet user-secrets (moved and rotated in C1, D-SEC-1/2). Git history before that remediation contains the real values of that time, and that history is on GitHub (phase-c4-costing, pushed 27 Nov 2026). The C0-C3 branches pushed on 10 Dec 2026 were cleaned copies (secrets blanked). The submitted Repomix contains the placeholder values only.
- **Affected functionality:** Authentication (JWT), database access
- **Source:** C1 D-SEC-1/2; C4 Step 1; maintainer 10 Dec 2026  |  **Requirement/ADR:** VAL-SEC-01; C1_SECRETS_REMEDIATION
- **Impact:** business - Anyone with old history could know historical credentials; harmful only if still in use.; technical - History remediation requires a rewrite (separate authorisation).
- **Evidence:** C1_DEFECT_REGISTER D-SEC-1/2 (resolved); 10 Dec 2026: tracked values verified to be placeholders; rotation check - the current database password and current JWT secret occur 0 times in the full Git history (git log --all -p), i.e. current credentials were never committed (values not recorded)
- **Workaround / restriction:** Rotate/invalidate any credential that appears in history; keep secrets in user-secrets/environment only.
- **Recommended correction:** Confirm current credentials differ from all historical values; decide on history remediation.
- **Owner / disposition:** Maintainer (history); Aliya (rotation check) - Sanitisation: done (placeholders). Rotation: confirmed - current credentials differ from every historical value. History remediation: NOT performed on the shared repository (requires separate authorisation); historical values are no longer valid. Release-blocking status retained until the maintainer records a scoped acceptance or authorises remediation.
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Baseline distribution gate

## SEC-4 - Database backup with real data in Git history

- **Status:** Security release blocker  |  **Severity:** High  |  **Priority:** P1  |  **Scope:** Original scope
- **Description:** backups/boutiquepos_backup_20261103_171935.sql (a database dump) was committed on 3 Nov 2026 (C2) and removed in the next commit; it remains in history on GitHub (phase-c4-costing). The C0-C3 branches pushed on 10 Dec 2026 were cleaned and do not contain it.
- **Affected functionality:** Data protection
- **Source:** Repository review before push (10 Dec 2026)  |  **Requirement/ADR:** Data protection; .gitignore 'C2 backups contain real data'
- **Impact:** business - Data in the dump is readable by anyone with repository access.; technical - Removal requires history rewrite of phase-c4-costing on GitHub.
- **Evidence:** git log -- backups/ (commits 056c26d, b30f950)
- **Workaround / restriction:** Keep repository private; restrict access.
- **Recommended correction:** Authorised history remediation of the shared branch; assess data sensitivity.
- **Owner / disposition:** Maintainer - Reported 10 Dec 2026; history rewrite not performed (requires separate authorisation).
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Baseline distribution gate

## SEC-5 - Secure deployment configuration not qualified

- **Status:** Deferred capability  |  **Severity:** Medium  |  **Priority:** P2  |  **Scope:** Original scope
- **Description:** Environment-specific secrets, deployment settings and production configuration need formal qualification (includes C1 D-SEC-3 docker-compose: Production environment, secrets from environment variables).
- **Affected functionality:** Deployment
- **Source:** Maintainer 10 Dec 2026; C1 D-SEC-3  |  **Requirement/ADR:** Deployment readiness
- **Impact:** business - Production deployment not yet qualified.; technical - Secret store / env handling to define.
- **Evidence:** docker-compose.yml
- **Workaround / restriction:** Development use only.
- **Recommended correction:** Deployment qualification with secret store.
- **Owner / disposition:** Maintainer - Carry forward into deployment qualification (maintainer 10 Dec 2026).
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Deployment qualification

## SEC-6 - JWT audience not validated

- **Status:** Open - pending maintainer disposition  |  **Severity:** Low  |  **Priority:** P3  |  **Scope:** Original scope
- **Description:** ValidateAudience = false in Infrastructure DependencyInjection; token audience set from Jwt:Issuer (inherited C1 D-SEC-4).
- **Affected functionality:** API security
- **Source:** Inherited from C1 defect register; re-checked in source 10 Dec 2026  |  **Requirement/ADR:** VAL-SEC-01
- **Impact:** business - Hardening item.; technical - See description.
- **Evidence:** DependencyInjection.cs line ~66 (10 Dec 2026)
- **Workaround / restriction:** None required for development use.
- **Recommended correction:** Harden as described.
- **Owner / disposition:** Maintainer - Inherited, not formally resolved; pending disposition.
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Security hardening / deployment qualification

## SEC-7 - Health endpoint reports 'Phase 10' version

- **Status:** Open - pending maintainer disposition  |  **Severity:** Low  |  **Priority:** P3  |  **Scope:** Original scope
- **Description:** Program.cs /health returns version 'Phase 10' (inherited C1 D-SEC-8).
- **Affected functionality:** API security
- **Source:** Inherited from C1 defect register; re-checked in source 10 Dec 2026  |  **Requirement/ADR:** VAL-SEC-01
- **Impact:** business - Hardening item.; technical - See description.
- **Evidence:** Program.cs line ~153
- **Workaround / restriction:** None required for development use.
- **Recommended correction:** Harden as described.
- **Owner / disposition:** Maintainer - Inherited, not formally resolved; pending disposition.
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Security hardening / deployment qualification

## SEC-8 - No rate limiting on anonymous endpoints

- **Status:** Open - pending maintainer disposition  |  **Severity:** Low  |  **Priority:** P3  |  **Scope:** Original scope
- **Description:** No rate limiter registered; anonymous sign-up/login have no abuse controls (inherited C1 D-SEC-11).
- **Affected functionality:** API security
- **Source:** Inherited from C1 defect register; re-checked in source 10 Dec 2026  |  **Requirement/ADR:** VAL-SEC-01
- **Impact:** business - Hardening item.; technical - See description.
- **Evidence:** No AddRateLimiter in API/Infrastructure
- **Workaround / restriction:** None required for development use.
- **Recommended correction:** Harden as described.
- **Owner / disposition:** Maintainer - Inherited, not formally resolved; pending disposition.
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Security hardening / deployment qualification

## SEC-9 - Anonymous allow-list by path segment

- **Status:** Open - pending maintainer disposition  |  **Severity:** Low  |  **Priority:** P3  |  **Scope:** Original scope
- **Description:** TenantResolverMiddleware allows anonymous paths by StartsWithSegments (inherited C1 D-SEC-9) - review intended prefixes.
- **Affected functionality:** API security
- **Source:** Inherited from C1 defect register; re-checked in source 10 Dec 2026  |  **Requirement/ADR:** VAL-SEC-01
- **Impact:** business - Hardening item.; technical - See description.
- **Evidence:** TenantResolverMiddleware.cs
- **Workaround / restriction:** None required for development use.
- **Recommended correction:** Harden as described.
- **Owner / disposition:** Maintainer - Inherited, not formally resolved; pending disposition.
- **Deployment applicability:** Standalone; Cloud; Hybrid  |  **Future phase / gate:** Security hardening / deployment qualification
