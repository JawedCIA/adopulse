#!/usr/bin/env bash
# Smoke tests for the AdoPulse container images and the Docker Compose demo (F-075).
# Run on the host (Git Bash on Windows, or any Linux/macOS shell) with Docker running:
#
#   tests/container/smoke.sh
#
# Stages the images' contents in the dev container (deploy/container/build.sh), builds both images, starts the demo
# (compose.demo.yaml) under its own project name and port, checks it, and removes it again with its volumes.
# Exit code 0 when every test passes, 1 otherwise.
#
# With SMOKE_APP_IMAGE and SMOKE_MOCK_IMAGE set, it checks those images instead of staging and building its own (the
# package workflow, through deploy/container/images.sh smoke). SMOKE_SKIP_SCAN=1 leaves out the secret scan of the
# image's files, which needs the dev container.

set -uo pipefail
export MSYS_NO_PATHCONV=1   # stop Git Bash rewriting /demo style container paths

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$ROOT" || exit 1

PREBUILT=0
[[ -n "${SMOKE_APP_IMAGE:-}" && -n "${SMOKE_MOCK_IMAGE:-}" ]] && PREBUILT=1
export ADOPULSE_IMAGE="${SMOKE_APP_IMAGE:-adopulse:smoke}" ADOPULSE_DEMO_MOCK_IMAGE="${SMOKE_MOCK_IMAGE:-adopulse-demo-mock:smoke}"
export ADOPULSE_HTTP_PORT="${SMOKE_PORT:-18090}"
PROJECT="adopulse-smoke"
BASE="http://localhost:$ADOPULSE_HTTP_PORT"
DEMO=(docker compose -p "$PROJECT" -f compose.demo.yaml)
APP="$PROJECT-adopulse-1"
NOCERT="$PROJECT-nocert"
MOCK="$PROJECT-mock-1"
JAR="$(mktemp)"
TMP="$(mktemp -d)"
HEADERS=(-H "X-AdoPulse-Request: 1" -H "Content-Type: application/json")
PASSWORD=""

FAILED=()
LAST_ERROR=""
fail() { LAST_ERROR="$1"; return 1; }

wait_healthy() {
  local status=""
  for _ in $(seq 1 60); do
    status="$(docker inspect -f '{{.State.Health.Status}}' "$APP" 2>/dev/null)"
    [[ "$status" == "healthy" ]] && return 0
    sleep 2
  done
  fail "AdoPulse did not become healthy (last: ${status:-no container})"
}

sign_in() { curl -s -o /dev/null -w '%{http_code}' -c "$JAR" -b "$JAR" "${HEADERS[@]}" \
  -d "{\"username\":\"demo-admin\",\"password\":\"$1\"}" "$BASE/api/auth/sign-in"; }

# ---------------------------------------------------------------------------

test_images_run_as_a_non_root_user() {
  local image user
  for image in "$ADOPULSE_IMAGE" "$ADOPULSE_DEMO_MOCK_IMAGE"; do
    user="$(docker image inspect -f '{{.Config.User}}' "$image")"
    [[ "$user" == "1654" ]] || fail "$image runs as '$user', not 1654" || return 1
  done
  local uids
  uids="$(docker top "$APP" -o pid,uid | tail -n +2 | awk '{ print $2 }' | sort -u)"
  [[ -n "$uids" ]] || fail "could not list the processes in $APP" || return 1
  [[ "$uids" == "1654" ]] || fail "processes in $APP run as: $(tr '\n' ' ' <<<"$uids")" || return 1
}

test_containers_have_a_read_only_filesystem_and_no_capabilities() {
  local container settings
  for container in "$APP" "$MOCK"; do
    settings="$(docker inspect -f '{{.HostConfig.ReadonlyRootfs}} {{.HostConfig.CapDrop}} {{.HostConfig.SecurityOpt}}' "$container")"
    [[ "$settings" == "true [ALL] [no-new-privileges:true]" ]] || fail "$container: $settings" || return 1
  done
}

test_adopulse_is_ready_and_serves_the_sign_in_page() {
  local ready page
  ready="$(curl -s "$BASE/health/ready")"
  [[ "$ready" == "Healthy" ]] || fail "/health/ready said '$ready'" || return 1
  page="$(curl -s "$BASE/")"
  grep -q '<div id="root">' <<<"$page" || fail "/ is not the web app" || return 1
  [[ "$(curl -s -o /dev/null -w '%{http_code}' "$BASE/api/me")" == "401" ]] || fail "/api/me answered without sign-in" || return 1
}

test_the_demo_admin_signs_in_changes_the_password_and_sees_the_demo() {
  local first me
  first="$("${DEMO[@]}" logs --no-log-prefix demo-admin | sed -n 's/^Password (shown once): //p' | tr -d '\r')"
  [[ -n "$first" ]] || fail "demo-admin printed no password" || return 1
  [[ "$(sign_in "$first")" == "204" ]] || fail "sign-in with the printed password failed" || return 1
  PASSWORD="Smoke-$(head -c 16 /dev/urandom | od -An -tx1 | tr -d ' \n')"
  [[ "$(curl -s -o /dev/null -w '%{http_code}' -c "$JAR" -b "$JAR" "${HEADERS[@]}" \
    -d "{\"currentPassword\":\"$first\",\"newPassword\":\"$PASSWORD\"}" "$BASE/api/me/password")" == "204" ]] \
    || fail "the password change failed" || return 1
  me="$(curl -s -b "$JAR" "$BASE/api/me")"
  grep -q '"demo":true' <<<"$me" && grep -q '"mustChangePassword":false' <<<"$me" || fail "/api/me: $me" || return 1
}

test_the_collector_reads_the_simulated_server_over_https() {
  local status
  for _ in $(seq 1 45); do
    status="$(curl -s -b "$JAR" "$BASE/api/collector/status")"
    grep -q '"job":"agents"[^}]*"lastSuccessAt":"' <<<"$status" && return 0
    sleep 2
  done
  fail "the agents job never succeeded: ${status:0:300}"
}

test_data_and_saved_tokens_survive_down_and_up() {
  "${DEMO[@]}" down >/dev/null 2>&1 || fail "docker compose down failed" || return 1
  "${DEMO[@]}" up -d >/dev/null 2>&1 || fail "docker compose up failed" || return 1
  wait_healthy || return 1
  rm -f "$JAR"
  [[ "$(sign_in "$PASSWORD")" == "204" ]] || fail "the changed password no longer signs in" || return 1
  local before
  before="$(date -u +%Y-%m-%dT%H:%M:%S)"
  for _ in $(seq 1 45); do
    # A run after the restart that succeeded means the saved PAT still decrypts with the kept keys.
    curl -s -b "$JAR" "$BASE/api/collector/status" | grep -o '"job":"agents"[^}]*"lastSuccessAt":"[^"]*' \
      | sed 's/.*"lastSuccessAt":"//' | cut -c1-19 | awk -v t="$before" '$0 > t { found = 1 } END { exit !found }' && return 0
    sleep 2
  done
  fail "no successful agents run after the restart"
}

test_without_its_certificate_adopulse_stops_and_says_why() {
  local out code
  docker rm -f "$NOCERT" >/dev/null 2>&1
  # It must stop at once; a run still going after 2 minutes fails with its last log lines, rather than hanging the job.
  out="$(timeout 120 docker run --name "$NOCERT" --read-only --tmpfs /tmp --cap-drop ALL "$ADOPULSE_IMAGE" 2>&1)"
  code=$?
  if (( code == 124 )); then
    out="$(docker logs --tail 30 "$NOCERT" 2>&1)"
    docker rm -f "$NOCERT" >/dev/null 2>&1
    fail "still running after 2 minutes without a certificate; last log lines: ${out:0:1500}"
    return 1
  fi
  docker rm -f "$NOCERT" >/dev/null 2>&1
  # Exit code 1, a normal exit: an unhandled exception's abort (134) did not end process 1 on arm64.
  (( code == 1 )) || fail "it should exit with code 1, not $code: ${out:0:600}" || return 1
  grep -q "DataProtection:CertificatePath is required" <<<"$out" || fail "no clear reason (exit $code): ${out:0:600}" || return 1
}

# The real install, as docs/INSTALL-DOCKER.md describes it: compose.yaml with compose.https.yaml in a folder of their
# own, the key-protection certificate, its password, and a TLS certificate as secret files, the first Admin made with
# docker compose run, and sign-in over HTTPS. Plain HTTP is published on 127.0.0.1 only.
test_the_real_install_runs_from_its_secret_files_and_serves_https() {
  command -v openssl >/dev/null || { fail "openssl is needed to make the test certificates"; return 1; }
  local dir="$TMP/install" password secrets
  # Windows programs (docker, Git for Windows' openssl) need a Windows path, as MSYS_NO_PATHCONV is set.
  command -v cygpath >/dev/null && dir="$(cygpath -m "$dir")"
  mkdir -p "$dir/secrets" && cp compose.yaml compose.https.yaml "$dir/"
  secrets="$dir/secrets"
  openssl rand -base64 32 | tr -d '\n' > "$secrets/key-protection-password.txt"
  openssl req -x509 -newkey rsa:3072 -nodes -days 30 -subj "/CN=AdoPulse key protection" \
    -keyout "$dir/kp.key" -out "$dir/kp.crt" >/dev/null 2>&1 \
    && openssl pkcs12 -export -inkey "$dir/kp.key" -in "$dir/kp.crt" -out "$secrets/key-protection.pfx" \
      -passout "file:$secrets/key-protection-password.txt" >/dev/null 2>&1 \
    && openssl req -x509 -newkey rsa:2048 -nodes -days 30 -subj "/CN=localhost" -addext "subjectAltName=DNS:localhost" \
      -keyout "$secrets/tls.key" -out "$secrets/tls.pem" >/dev/null 2>&1 \
    || { fail "could not make the test certificates"; return 1; }
  # The container's user (uid 1654) must read them; the guide uses chown, which needs root.
  chmod 644 "$secrets"/*

  INSTALL=(docker compose -p "$PROJECT-install" --project-directory "$dir" -f "$dir/compose.yaml" -f "$dir/compose.https.yaml")
  local http=$((ADOPULSE_HTTP_PORT + 1)) https=$((ADOPULSE_HTTP_PORT + 2))
  export ADOPULSE_HTTPS_BIND=127.0.0.1 ADOPULSE_HTTPS_PORT="$https"
  ADOPULSE_HTTP_PORT="$http" timeout 600 "${INSTALL[@]}" up -d >"$TMP/install-up.log" 2>&1 \
    || { fail "the install did not start: $(tail -n 5 "$TMP/install-up.log" | tr '\n' ' ')"; return 1; }
  local app="$PROJECT-install-adopulse-1" status=""
  for _ in $(seq 1 60); do
    status="$(docker inspect -f '{{.State.Health.Status}}' "$app" 2>/dev/null)"
    [[ "$status" == "healthy" ]] && break
    sleep 2
  done
  [[ "$status" == "healthy" ]] || fail "the install did not become healthy (last: ${status:-no container}): $(docker logs --tail 5 "$app" 2>&1 | tr '\n' ' ')" || return 1

  password="Smoke-$(openssl rand -hex 12)"
  printf '%s\n' "$password" | ADOPULSE_HTTP_PORT="$http" "${INSTALL[@]}" run --rm -T adopulse create-admin --username smoke-admin \
    >"$TMP/create-admin.log" 2>&1 || { fail "create-admin failed: $(tail -n 3 "$TMP/create-admin.log" | tr '\n' ' ')"; return 1; }

  local code
  code="$(curl -s -o /dev/null -w '%{http_code}' --cacert "$secrets/tls.pem" "${HEADERS[@]}" \
    -d "{\"username\":\"smoke-admin\",\"password\":\"$password\"}" "https://localhost:$https/api/auth/sign-in")"
  [[ "$code" == "204" ]] || fail "sign-in over HTTPS answered $code" || return 1
  [[ "$(curl -s "http://127.0.0.1:$http/health/ready")" == "Healthy" ]] || fail "plain HTTP on 127.0.0.1 did not answer" || return 1
  docker port "$app" 8080 | grep -qv '^127\.0\.0\.1:' && { fail "plain HTTP is published beyond 127.0.0.1: $(docker port "$app" 8080 | tr '\n' ' ')"; return 1; }
  return 0
}

test_the_adopulse_image_holds_no_mock_and_no_secret() {
  local container
  container="$(docker create "$ADOPULSE_IMAGE")" || fail "docker create failed" || return 1
  docker export "$container" | tar -t > "$TMP/files.txt" 2>/dev/null
  docker export "$container" | tar -x -C "$TMP" app 2>/dev/null
  docker rm "$container" >/dev/null
  grep -q 'app/AdoPulse.Api.dll' "$TMP/files.txt" || fail "the image has no AdoPulse.Api.dll" || return 1
  grep -qi 'mockado\|appsettings.Development.json' "$TMP/files.txt" && { fail "the image holds the mock or development settings"; return 1; }
  local rel="${TMP_REL:-.tmp/container-smoke}"
  rm -rf "$rel" && mkdir -p "$rel" && cp -R "$TMP/app" "$rel/app"
  docker compose -f compose.dev.yaml run --rm -T dev gitleaks dir --no-banner --redact "$rel/app" >"$TMP/leaks.txt" 2>&1
  local rc=$?
  rm -rf "$rel"
  [[ "$rc" == "0" ]] || fail "gitleaks found something in the image: $(tail -n 5 "$TMP/leaks.txt")" || return 1
}

TESTS=(
  test_images_run_as_a_non_root_user
  test_containers_have_a_read_only_filesystem_and_no_capabilities
  test_adopulse_is_ready_and_serves_the_sign_in_page
  test_the_demo_admin_signs_in_changes_the_password_and_sees_the_demo
  test_the_collector_reads_the_simulated_server_over_https
  test_data_and_saved_tokens_survive_down_and_up
  test_without_its_certificate_adopulse_stops_and_says_why
  test_the_real_install_runs_from_its_secret_files_and_serves_https
)
SKIPPED=()
if [[ "${SMOKE_SKIP_SCAN:-0}" == "1" ]]; then
  SKIPPED+=(test_the_adopulse_image_holds_no_mock_and_no_secret)
else
  TESTS+=(test_the_adopulse_image_holds_no_mock_and_no_secret)
fi

INSTALL=()
cleanup() {
  "${DEMO[@]}" down --volumes >/dev/null 2>&1 || true
  docker rm -f "$NOCERT" >/dev/null 2>&1 || true
  (( ${#INSTALL[@]} )) && { "${INSTALL[@]}" down --volumes >/dev/null 2>&1 || true; }
  rm -rf "$TMP" "$JAR"
}
trap cleanup EXIT

if ! command -v docker >/dev/null 2>&1; then
  echo "docker not found" >&2; exit 1
fi

if (( PREBUILT )); then
  echo "Checking $ADOPULSE_IMAGE and $ADOPULSE_DEMO_MOCK_IMAGE ..."
else
  echo "Staging the images' contents in the dev container ..."
  docker compose -f compose.dev.yaml run --rm -T dev ./deploy/container/build.sh >"$TMP/build.log" 2>&1 \
    || { tail -n 20 "$TMP/build.log"; echo "FAIL staging"; exit 1; }
  echo "Building $ADOPULSE_IMAGE and $ADOPULSE_DEMO_MOCK_IMAGE ..."
  docker build -q -f deploy/container/Dockerfile -t "$ADOPULSE_IMAGE" artifacts/container/adopulse >/dev/null \
    && docker build -q -f deploy/container/mock.Dockerfile -t "$ADOPULSE_DEMO_MOCK_IMAGE" artifacts/container/mock >/dev/null \
    || { echo "FAIL building the images"; exit 1; }
fi
echo "Starting the demo on $BASE ..."
"${DEMO[@]}" down --volumes >/dev/null 2>&1
# up waits for demo-init, migrate, and demo-admin to finish: a crashed one must fail the run, not hang it.
timeout 600 "${DEMO[@]}" up -d >"$TMP/up.log" 2>&1 \
  || { cat "$TMP/up.log"; "${DEMO[@]}" logs --tail 30; echo "FAIL starting the demo (or it took over 10 minutes)"; exit 1; }
wait_healthy || { echo "FAIL $LAST_ERROR"; "${DEMO[@]}" logs --tail 30; exit 1; }

for t in "${TESTS[@]}"; do
  LAST_ERROR=""
  if "$t"; then
    printf 'ok   %s\n' "$t"
  else
    printf 'FAIL %s\n     %s\n' "$t" "${LAST_ERROR:-failed}"
    FAILED+=("$t")
  fi
done

for t in "${SKIPPED[@]}"; do
  printf 'skip %s\n     (SMOKE_SKIP_SCAN=1: needs the dev container)\n' "$t"
done

echo
if (( ${#FAILED[@]} )); then
  echo "${#FAILED[@]} of ${#TESTS[@]} container smoke tests failed"
  exit 1
fi
echo "all ${#TESTS[@]} container smoke tests passed${SKIPPED:+ (${#SKIPPED[@]} skipped)}"
