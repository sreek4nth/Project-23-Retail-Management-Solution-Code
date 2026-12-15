#!/usr/bin/env bash
# W1 B4: runtime smoke test against a running containerised environment.
# Usage: scripts/smoke-test.sh [base_url]   (default http://127.0.0.1:8080)
set -euo pipefail
BASE="${1:-http://127.0.0.1:8080}"
fail() { echo "SMOKE FAIL: $*" >&2; exit 1; }

echo "Waiting for $BASE/health/ready ..."
for i in $(seq 1 60); do
  code=$(curl -s -o /dev/null -w '%{http_code}' "$BASE/health/ready" || true)
  [ "$code" = "200" ] && break
  sleep 2
done
[ "$code" = "200" ] || fail "readiness did not reach 200 (last $code)"

live=$(curl -s -D - "$BASE/health/live" -H 'X-Correlation-ID: smoke-1')
echo "$live" | grep -qi '^x-correlation-id: smoke-1' || fail "correlation id not echoed"

ready=$(curl -s "$BASE/health/ready")
echo "$ready" | grep -q '"database":"connected"' || fail "readiness body unexpected: $ready"
echo "$ready" | grep -qi 'exception\|password' && fail "readiness body leaks details"

page=$(curl -s "$BASE/")
echo "$page" | grep -qi '<div id="root"' || fail "SPA index.html not served"

code=$(curl -s -o /dev/null -w '%{http_code}' "$BASE/api/products")
[ "$code" = "401" ] || fail "unauthenticated API call returned $code, expected 401"

echo "SMOKE PASS: readiness 200, correlation id echoed, no detail leak, SPA served, API requires auth"