# C2 — Local Runtime ADR

**Phase:** Conversion Phase C2 (Standalone Local Runtime)
**Date:** 2026-11-03
**Status:** Proposed
**Reviewer:** me2unni

## 1. Purpose
This document records the architectural decisions for deploying BoutiquePOS as a standalone local runtime, satisfying the C2 entry gate.

## 2. DEC-01: Target Operating System
**Decision:** Windows 10/11 (64-bit).
**Rationale:** The Indian boutique retail profile predominantly uses Windows-based billing PCs.
**Implication:** The local host, database service, and scripts will target the Windows environment.

## 3. DEC-03: Local PostgreSQL Deployment
**Decision:** Local PostgreSQL 16 running as a Windows Service (`postgresql-x64-16`).
**Rationale:** PostgreSQL is the accepted C1 baseline. Running as a service ensures it starts automatically on boot, independent of POS app login.
**Implication:** The API connects to `localhost:5432`.

## 4. DEC-11: Offline Authentication Policy
**Decision:** Local stateless JWT authentication with extended expiry.
**Rationale:** The shop must start and authenticate even if the cloud is unreachable.
**Implication:** The API validates JWTs locally. Revocation converges when online.

## 5. DEC-02: Single-Counter Topology
**Decision:** The local runtime hosts the API and DB on `localhost` (bound to `127.0.0.1`), preventing external LAN access.
