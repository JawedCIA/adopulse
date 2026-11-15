#!/usr/bin/env bash
# Local development stack (F-020): the mock Azure DevOps server, the API, and the web dev server.
# Run it inside the dev container, from the repository root:
#
#   docker compose -f compose.dev.yaml run --rm --service-ports dev ./scripts/dev-stack.sh
#
# Then open http://localhost:5173. The API signs you in as the Development user (Admin).
# The mock's PAT and admin key are generated fresh on every start and printed below; they are
# throwaway local values, never written to a file.

set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."

MOCK_URL="http://127.0.0.1:5080"
API_URL="http://127.0.0.1:5100"
LOGS="/tmp/adopulse-dev"
mkdir -p "$LOGS"

random() { head -c 12 /dev/urandom | od -An -tx1 | tr -d ' \n'; }
MOCK_PAT="local-pat-$(random)"
MOCK_ADMIN_KEY="local-admin-$(random)"

pids=()
cleanup() { for pid in "${pids[@]}"; do kill "$pid" 2>/dev/null || true; done; }
trap cleanup EXIT INT TERM

wait_for() {
  local name="$1" url="$2"
  for _ in $(seq 1 90); do
    if curl -fsS -o /dev/null "$url"; then return 0; fi
    sleep 1
  done
  echo "$name did not become healthy; see $LOGS" >&2
  exit 1
}

if [[ ! -f web/node_modules/.package-lock.json ]]; then
  npm --prefix web ci --no-audit
fi

echo "Building..."
dotnet build AdoPulse.slnx -v q --nologo > "$LOGS/build.log" 2>&1 || { tail -n 30 "$LOGS/build.log"; exit 1; }

MockAdo__Pat="$MOCK_PAT" MockAdo__AdminKey="$MOCK_ADMIN_KEY" ASPNETCORE_URLS="$MOCK_URL" \
  dotnet run --project src/AdoPulse.MockAdo --no-build --no-launch-profile > "$LOGS/mock.log" 2>&1 &
pids+=($!)

ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS="$API_URL" \
  dotnet run --project src/AdoPulse.Api --no-build --no-launch-profile > "$LOGS/api.log" 2>&1 &
pids+=($!)

wait_for "Mock Azure DevOps" "$MOCK_URL/healthz"
wait_for "AdoPulse API" "$API_URL/health/ready"

cat <<EOF

  AdoPulse dev stack is starting the web app...

  Web app:   http://localhost:5173   (signed in as the Development user, Admin)
  Logs:      $LOGS

  To add the mock in Settings > Add connection:
    Base URL      $MOCK_URL
    Collections   DefaultCollection
    Token         $MOCK_PAT

EOF

VITE_API_PROXY="$API_URL" npm --prefix web run dev
