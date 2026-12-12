#!/usr/bin/env bash
# Smoke tests for the containerized dev toolchain (F-004).
# Run on the host (Git Bash on Windows, or any Linux/macOS shell) with Docker running:
#
#   tests/devenv/smoke.sh
#
# Builds the dev image if needed, then checks the image and the compose service.
# Exit code 0 when every test passes, 1 otherwise.

set -uo pipefail
export MSYS_NO_PATHCONV=1   # stop Git Bash rewriting /src style container paths

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$ROOT" || exit 1

DOCKERFILE="deploy/dev/Dockerfile"
IMAGE="adopulse-dev:local"
TMP_REL=".tmp/devenv-smoke"   # outside src/ and tests/, so the architecture tests never see it
COMPOSE=(docker compose -f compose.dev.yaml)

dev() { "${COMPOSE[@]}" run --rm -T dev "$@"; }
pinned() { sed -n "s/^ARG $1=//p" "$DOCKERFILE" | head -n 1; }

FAILED=()
LAST_ERROR=""
fail() { LAST_ERROR="$1"; return 1; }

# ---------------------------------------------------------------------------

test_tools_match_pinned_versions() {
  local want_dotnet want_node want_gitleaks out
  want_dotnet="$(pinned DOTNET_SDK_VERSION)"
  want_node="$(pinned NODE_VERSION)"
  want_gitleaks="$(pinned GITLEAKS_VERSION)"
  [[ -n "$want_dotnet" && -n "$want_node" && -n "$want_gitleaks" ]] \
    || fail "Dockerfile must declare DOTNET_SDK_VERSION, NODE_VERSION, GITLEAKS_VERSION" || return 1

  out="$(dev bash -c 'dotnet --version; node --version; npm --version >/dev/null && echo npm-ok; gitleaks version')" \
    || fail "could not run tools in the container: $out" || return 1
  mapfile -t lines <<< "$out"
  [[ "${lines[0]:-}" == "$want_dotnet" ]] || fail "dotnet ${lines[0]:-?}, expected $want_dotnet" || return 1
  [[ "${lines[1]:-}" == "v$want_node" ]] || fail "node ${lines[1]:-?}, expected v$want_node" || return 1
  [[ "${lines[2]:-}" == "npm-ok" ]] || fail "npm is not usable" || return 1
  [[ "${lines[3]#v}" == "$want_gitleaks" ]] || fail "gitleaks ${lines[3]:-?}, expected $want_gitleaks" || return 1
}

test_each_version_is_declared_once() {
  local name count
  for name in DOTNET_SDK_VERSION NODE_VERSION GITLEAKS_VERSION; do
    count="$(grep -cE "^ARG $name=" "$DOCKERFILE")"
    [[ "$count" == "1" ]] || fail "$name is declared $count times in $DOCKERFILE" || return 1
  done
  grep -qE '^FROM [^ ]+:\$\{DOTNET_SDK_VERSION\}-' "$DOCKERFILE" \
    || fail "base image tag must come from DOTNET_SDK_VERSION" || return 1
}

test_runs_as_non_root() {
  local uid
  uid="$(dev id -u)" || fail "could not run id" || return 1
  [[ "$uid" != "0" ]] || fail "container runs as root" || return 1
}

test_image_contains_no_repo_files() {
  local files
  # The base image's user skeleton (.bashrc, .profile, .bash_logout) is expected; anything else is not.
  files="$(docker run --rm --entrypoint find "$IMAGE" /src /home/app -type f \
             ! -path /home/app/.bashrc ! -path /home/app/.profile ! -path /home/app/.bash_logout)" \
    || fail "could not inspect image $IMAGE" || return 1
  [[ -z "$files" ]] || fail "image contains files under /src or /home/app: $(head -n 5 <<< "$files")" || return 1
}

test_dockerfile_has_no_copy_or_add() {
  ! grep -qiE '^[[:space:]]*(COPY|ADD)[[:space:]]' "$DOCKERFILE" \
    || fail "$DOCKERFILE must not COPY or ADD files into the image" || return 1
  [[ "$(grep -vE '^[[:space:]]*(#|$)' deploy/dev/.dockerignore)" == "*" ]] \
    || fail "deploy/dev/.dockerignore must exclude everything (*)" || return 1
}

test_caches_and_node_modules_are_volumes() {
  local path mounts
  mounts="$(dev cat /proc/mounts)" || fail "could not read mounts" || return 1
  for path in /src/web/node_modules /home/app/.nuget/packages /home/app/.npm /home/app/artifacts; do
    grep -q " $path " <<< "$mounts" || fail "$path is not a mounted volume" || return 1
  done
  dev bash -c 'for d in /src/web/node_modules /home/app/.nuget/packages /home/app/.npm /home/app/artifacts; do
                 touch "$d/.write-test" && rm "$d/.write-test" || exit 1; done' \
    || fail "a volume is not writable by the container user" || return 1
}

test_build_output_stays_out_of_working_tree() {
  rm -rf "$TMP_REL"; mkdir -p "$TMP_REL"
  # Stop the throwaway project from inheriting the repo's build and package settings.
  echo '<Project />' > "$TMP_REL/Directory.Build.props"
  echo '<Project />' > "$TMP_REL/Directory.Packages.props"
  local log
  log="$(dev bash -c "cd /src/$TMP_REL && dotnet new console -n SmokeApp -o SmokeApp --force >/dev/null \
                      && dotnet build SmokeApp -v q --nologo" 2>&1)" \
    || fail "dotnet build failed in the container: $(tail -n 5 <<< "$log")" || return 1
  [[ -f "$TMP_REL/SmokeApp/SmokeApp.csproj" ]] || fail "project was not created in the bind mount" || return 1
  local leaked
  leaked="$(find "$TMP_REL" -type d \( -name bin -o -name obj \))"
  [[ -z "$leaked" ]] || fail "build output leaked into the working tree: $leaked" || return 1
}

test_build_output_persists_between_runs() {
  # Runs after test_build_output_stays_out_of_working_tree, in a new container.
  dev bash -c 'ls /home/app/artifacts/bin/SmokeApp/debug/SmokeApp.dll >/dev/null' \
    || fail "build output from the previous run is not in the artifacts volume" || return 1
}

VERIFY_OUT=""
VERIFY_RC=""
run_verify_once() {
  [[ -n "$VERIFY_RC" ]] && return 0
  VERIFY_OUT="$(dev ./verify.sh 2>&1)"; VERIFY_RC=$?
}

test_verify_passes_in_container() {
  run_verify_once
  [[ "$VERIFY_RC" == "0" ]] || fail "verify.sh failed in the container: $(tail -n 15 <<< "$VERIFY_OUT")" || return 1
  grep -q "VERIFIED (full mode)" <<< "$VERIFY_OUT" || fail "verify.sh did not run in full mode" || return 1
}

test_gitleaks_is_used_by_verify() {
  run_verify_once
  ! grep -q "gitleaks not installed" <<< "$VERIFY_OUT" || fail "verify.sh fell back to the basic secret scan" || return 1
  grep -qE "ok +gitleaks" <<< "$VERIFY_OUT" || fail "verify.sh did not report a gitleaks pass" || return 1
}

test_docs_describe_container_workflow() {
  local doc cmd='docker compose -f compose.dev.yaml run --rm dev ./verify.sh'
  for doc in CLAUDE.md docs/KICKOFF.md README.md; do
    grep -qF -- "$cmd" "$doc" || fail "$doc does not document '$cmd'" || return 1
  done
  ! grep -qE 'winget install Microsoft\.DotNet|Development runs natively' CLAUDE.md docs/KICKOFF.md README.md \
    || fail "docs still tell contributors to install the toolchain on the host" || return 1
}

# The gate and the end-to-end check refuse to run on the host, where they would fail for no reason in the code.
test_container_only_scripts_refuse_the_host() {
  local script out rc
  for script in ./verify.sh tests/devenv/dev-stack-check.sh deploy/container/build.sh; do
    out="$(env -u ADOPULSE_DEV_CONTAINER bash "$script" 2>&1)"; rc=$?
    [[ "$rc" == "2" ]] || fail "$script ran on the host (exit $rc)" || return 1
    grep -q "runs only inside the dev container" <<< "$out" || fail "$script did not say why it stopped" || return 1
  done
}

cleanup() {
  rm -rf "$TMP_REL"
  "${COMPOSE[@]}" run --rm -T dev bash -c 'rm -rf /home/app/artifacts/*/SmokeApp' >/dev/null 2>&1 || true
}

# ---------------------------------------------------------------------------

test_verify_keeps_failing_test_details() {
  # F-099: the gate keeps whole test runs in a gitignored folder and names each failing test with its message.
  git check-ignore -q artifacts/verify/all-tests.log || fail "artifacts/verify/ must be gitignored" || return 1
  grep -q 'run_tests "all tests"' verify.sh || fail "verify.sh must run the .NET tests through run_tests" || return 1
  grep -q 'run_tests "frontend tests"' verify.sh || fail "verify.sh must run the frontend tests through run_tests" || return 1
  local dotnet vitest
  dotnet="$(dev bash scripts/failing-tests.sh tests/devenv/fixtures/dotnet-failure.log)" \
    || fail "failing-tests.sh failed on the .NET sample" || return 1
  grep -q 'Failed AdoPulse.Collector.Tests.PullRequestsJobTests.A_run_stops_reading_in_time_and_succeeds' <<<"$dotnet" \
    && grep -q 'Actual:   "failed"' <<<"$dotnet" \
    && grep -q 'PullRequestsJobTests.cs:line 297' <<<"$dotnet" \
    || fail "the .NET failure lost its name, message, or stack trace: $dotnet" || return 1
  ! grep -q 'Passed \|frame five' <<<"$dotnet" \
    || fail "the .NET summary kept passing tests or deep frames: $dotnet" || return 1
  vitest="$(dev bash scripts/failing-tests.sh tests/devenv/fixtures/vitest-failure.log)" \
    || fail "failing-tests.sh failed on the Vitest sample" || return 1
  grep -q 'FAIL  src/features/wall/rotation.test.ts > rotation from the address > is off without rotate' <<<"$vitest" \
    && grep -q 'AssertionError: expected { seconds: null }' <<<"$vitest" \
    || fail "the Vitest failure lost its name or message: $vitest" || return 1
}

TESTS=(
  test_each_version_is_declared_once
  test_dockerfile_has_no_copy_or_add
  test_docs_describe_container_workflow
  test_container_only_scripts_refuse_the_host
  test_tools_match_pinned_versions
  test_runs_as_non_root
  test_image_contains_no_repo_files
  test_caches_and_node_modules_are_volumes
  test_build_output_stays_out_of_working_tree
  test_build_output_persists_between_runs
  test_verify_passes_in_container
  test_gitleaks_is_used_by_verify
  test_verify_keeps_failing_test_details
)

if ! command -v docker >/dev/null 2>&1; then
  echo "docker not found" >&2; exit 1
fi
if [[ ! -f compose.dev.yaml || ! -f "$DOCKERFILE" ]]; then
  echo "FAIL compose.dev.yaml or $DOCKERFILE is missing" >&2; exit 1
fi

echo "Building $IMAGE ..."
"${COMPOSE[@]}" build -q dev || { echo "FAIL image build" >&2; exit 1; }
trap cleanup EXIT

for t in "${TESTS[@]}"; do
  LAST_ERROR=""
  if "$t"; then
    printf 'ok   %s\n' "$t"
  else
    printf 'FAIL %s\n     %s\n' "$t" "${LAST_ERROR:-failed}"
    FAILED+=("$t")
  fi
done

echo
if (( ${#FAILED[@]} )); then
  echo "${#FAILED[@]} of ${#TESTS[@]} smoke tests failed"
  exit 1
fi
echo "all ${#TESTS[@]} smoke tests passed"
