#!/usr/bin/env bash
# Checks the local development stack end to end (F-020). Run inside the dev container:
#
#   docker compose -f compose.dev.yaml run --rm -T dev bash tests/devenv/dev-stack-check.sh
#
# Starts scripts/dev-stack.sh, then talks to the API only through the web dev server's /api proxy,
# as the browser does. Exit 0 when every test passes.

set -uo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../.."

WEB="http://127.0.0.1:5173"
OUT="$(mktemp)"
FAILED=0

./scripts/dev-stack.sh > "$OUT" 2>&1 &
STACK=$!
cleanup() { kill "$STACK" 2>/dev/null; pkill -f "AdoPulse.(Api|MockAdo)" 2>/dev/null; pkill -f vite 2>/dev/null; rm -f "$OUT" "$OUT.body"; }
trap cleanup EXIT

for _ in $(seq 1 180); do
  curl -fs -o /dev/null "$WEB/" && break
  sleep 1
done

check() { if "$@"; then echo "ok   $1"; else echo "FAIL $1"; FAILED=1; fi; }

test_web_app_is_served() {
  curl -fsS "$WEB/" | grep -q '<div id="root"></div>'
}

test_api_answers_through_the_proxy_as_the_dev_user() {
  curl -fsS "$WEB/api/me" | grep -q '"roles":\["Viewer","Operator","Admin"\]'
}

test_a_connection_to_the_mock_can_be_added_and_listed() {
  local pat base name status
  pat="$(sed -n 's/^ *Token *//p' "$OUT" | head -n 1)"
  base="$(sed -n 's/^ *Base URL *//p' "$OUT" | head -n 1)"
  [[ -n "$pat" && -n "$base" ]] || return 1
  # The dev database outlives the stack, so each run adds a profile under a name of its own.
  name="Local mock check $(date +%s)-$RANDOM"
  status="$(curl -sS -o "$OUT.body" -w '%{http_code}' -X POST "$WEB/api/admin/connections" \
    -H 'Content-Type: application/json' -H 'X-AdoPulse-Request: 1' \
    -d "{\"name\":\"$name\",\"kind\":\"Server\",\"baseUrl\":\"$base\",\"collections\":[\"DefaultCollection\"],\"apiVersion\":\"7.0\",\"authMode\":\"Pat\",\"secret\":\"$pat\"}")"
  if [[ "$status" != 201 ]]; then echo "     POST returned $status: $(cat "$OUT.body")"; return 1; fi
  curl -fsS "$WEB/api/connections" | grep -q "\"name\":\"$name\""
}

test_the_mock_accepts_the_printed_token() {
  local pat
  pat="$(sed -n 's/^ *Token *//p' "$OUT" | head -n 1)"
  curl -fsS -u ":$pat" "http://127.0.0.1:5080/DefaultCollection/_apis/projects?api-version=7.0" | grep -q '"count":'
}

check test_web_app_is_served
check test_api_answers_through_the_proxy_as_the_dev_user
check test_a_connection_to_the_mock_can_be_added_and_listed
check test_the_mock_accepts_the_printed_token

if (( FAILED )); then
  echo; echo "Stack output:"; tail -n 40 "$OUT"
  exit 1
fi
echo; echo "dev stack checks passed"
