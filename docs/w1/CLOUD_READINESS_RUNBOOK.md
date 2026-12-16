# W1 cloud readiness runbook (A1–A4, B1–B4)

Synthetic data only. No live customer data and no cloud deployment (B5 pending DEC-10).

## Configuration and secrets (A1, ENG-08)
- The API refuses to start if `Jwt:Secret` is missing, a known placeholder (`SET_VIA_USER_SECRETS_OR_ENV`, `CHANGE_THIS_TO_A_SECURE_32_CHAR_KEY`) or under 32 bytes. Applies in every environment.
- Supply secrets only through the environment or a secret store: `Jwt__Secret`, `ConnectionStrings__DefaultConnection`. Never commit them.
- Local laptop: keep real values in your local `appsettings.json` override or user secrets, never in Git.

## Operations (A2–A4)
- `/health/live`: process up. `/health/ready`: database reachable (503 `degraded` otherwise; details only in the server log).
- Every response carries `X-Correlation-ID` (reused if the caller sends a safe value). The ID is in the log scope.
- JSON console logs: `Logging__Console__FormatterName=json`, `Logging__Console__FormatterOptions__IncludeScopes=true` (set by default in the image).
- Behind a load balancer set `ForwardedHeaders__KnownProxies=<proxy IP>[,<IP>]`. Empty means forwarded headers are ignored.

## Containers (B1, B2)
```
docker build --target runtime  -t retail-api:<commit-sha> .
docker build --target migrator -t retail-migrator:<commit-sha> .
```
The migrator runs the EF Core migrations bundle once, as its own job. EF Core takes a migration lock, so overlapping runs wait.

## Isolated test environment (B4)
```
export IMAGE_TAG=<commit-sha>
export POSTGRES_PASSWORD="$(openssl rand -hex 24)"
export JWT_SECRET="$(openssl rand -base64 48)"
docker compose up -d          # db (not published) -> migrate (once) -> api on 127.0.0.1:8080
bash scripts/smoke-test.sh    # readiness, correlation ID, no leak, SPA served, API requires auth
docker compose down -v
```

## CI (B3)
`.github/workflows/ci.yml` runs on every push and PR: backend build + migrations on a fresh `boutiquepos_c1` + full regression (fails if any test did not execute), frontend typecheck/tests/build, both images tagged with the commit SHA + smoke test, and a sanitized Repomix with SHA-256. Evidence is uploaded as artifacts (90 days). Permissions are read-only, and there is no deploy step.