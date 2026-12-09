#!/usr/bin/env bash
# verify.sh: the single quality gate for this repo.
# A feature is not done until this passes. Agents and humans run the same gate.
#
# Usage:
#   ./verify.sh            full gate (default)
#   ./verify.sh --quick    ledger, markers, security patterns, backend build and unit tests
#   ./verify.sh --offline  skip checks that need internet (vulnerability feeds)
#   ./verify.sh --help
#
# Exit codes: 0 passed, 1 one or more checks failed, 2 bad usage (or not in the dev container).

# Only in the dev container (F-004): it pins the SDK, Node, and gitleaks this gate expects. On the host the checks
# would fail for reasons that have nothing to do with the code.
if [[ "${ADOPULSE_DEV_CONTAINER:-}" != "1" ]]; then
  echo "verify.sh runs only inside the dev container. Use:" >&2
  echo "  docker compose -f compose.dev.yaml run --rm -T dev ./verify.sh $*" >&2
  exit 2
fi

# No `set -e` on purpose: the gate collects every failure and reports them together.
set -uo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$ROOT" || exit 1

MODE="full"
OFFLINE="${VERIFY_OFFLINE:-0}"
for arg in "$@"; do
  case "$arg" in
    --quick)   MODE="quick" ;;
    --offline) OFFLINE="1" ;;
    -h|--help) sed -n '2,11p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;;
    *) echo "Unknown option: $arg (try --help)" >&2; exit 2 ;;
  esac
done

if [[ -t 1 ]]; then
  RED=$'\e[31m'; GREEN=$'\e[32m'; YELLOW=$'\e[33m'; BOLD=$'\e[1m'; RESET=$'\e[0m'
else
  RED=""; GREEN=""; YELLOW=""; BOLD=""; RESET=""
fi

FAILURES=()
WARNINGS=()
TMP_DIR="$(mktemp -d)"
trap 'rm -rf "$TMP_DIR"' EXIT

step() { printf '\n%s==> %s%s\n' "$BOLD" "$1" "$RESET"; }
ok()   { printf '    %sok%s   %s\n' "$GREEN" "$RESET" "$1"; }
warn() { printf '    %swarn%s %s\n' "$YELLOW" "$RESET" "$1"; WARNINGS+=("$1"); }
fail() { printf '    %sFAIL%s %s\n' "$RED" "$RESET" "$1"; FAILURES+=("$1"); }
have() { command -v "$1" >/dev/null 2>&1; }
indent() { sed 's/^/         /'; }

# generated_unchanged <label> <file> <how to regenerate>: a generated file must match its committed (staged) copy.
generated_unchanged() {
  if git diff --quiet -- "$2"; then
    ok "$1"
  else
    fail "$1: $2 differs from the committed copy. $3, then commit the result."
    git diff --stat -- "$2" | indent
  fi
}

# run <label> <command...>: runs quietly, prints the tail of the output on failure.
# Returns the command's status so callers can stop a section early.
run() {
  local label="$1"; shift
  local log="$TMP_DIR/run.log"
  if "$@" >"$log" 2>&1; then
    ok "$label"
    return 0
  fi
  fail "$label"
  tail -n 40 "$log" | indent
  return 1
}

# run_tests <label> <command...> (F-099): like run, but keeps the whole output in artifacts/verify/ (gitignored) and,
# on failure, prints each failing test with its message and the first lines of its stack trace (scripts/failing-tests.sh),
# then the log's path.
VERIFY_LOGS="artifacts/verify"
run_tests() {
  local label="$1"; shift
  mkdir -p "$VERIFY_LOGS"
  local log
  log="$VERIFY_LOGS/$(printf '%s' "$label" | tr -c 'A-Za-z0-9' '-' | sed 's/--*/-/g; s/-$//').log"
  if "$@" >"$log" 2>&1; then
    ok "$label"
    return 0
  fi
  fail "$label"
  local failures="$TMP_DIR/failures.txt"
  scripts/failing-tests.sh "$log" >"$failures"
  if [[ -s "$failures" ]]; then
    indent <"$failures"
  else
    tail -n 40 "$log" | indent
  fi
  printf '         Full output: %s\n' "$log"
  return 1
}

# source_files <dir> <extension regex>: tracked and untracked (not ignored) files.
source_files() {
  local dir="$1" ext="$2"
  [[ -d "$dir" ]] || return 0
  if git rev-parse --is-inside-work-tree >/dev/null 2>&1; then
    git ls-files --cached --others --exclude-standard -- "$dir"
  else
    find "$dir" -type f \
      -not -path '*/node_modules/*' -not -path '*/bin/*' -not -path '*/obj/*' -not -path '*/dist/*'
  fi | grep -E "$ext" | while IFS= read -r f; do [[ -f "$f" ]] && printf '%s\n' "$f"; done
}

CODE_EXT='\.(cs|ts|tsx|js|jsx|mjs)$'

# ---------------------------------------------------------------------------
# 1. Feature ledger
# ---------------------------------------------------------------------------
declare -A FEATURE_STATUS=()

ledger_flush() {
  [[ -z "$L_ID" ]] && return 0
  local prefix="$L_ID"

  if [[ -n "${FEATURE_STATUS[$L_ID]+x}" ]]; then
    fail "$prefix: duplicate feature ID"
  fi

  case "$L_STATUS" in
    planned|in-progress|done|deferred) ;;
    "") fail "$prefix: missing '- Status:' line"; L_STATUS="unknown" ;;
    *)  fail "$prefix: invalid status '$L_STATUS' (planned, in-progress, done, deferred)" ;;
  esac
  FEATURE_STATUS[$L_ID]="$L_STATUS"

  if (( L_OPEN + L_CLOSED == 0 )); then
    fail "$prefix: no acceptance criteria"
  fi

  if [[ "$L_STATUS" == "done" ]]; then
    (( L_OPEN > 0 )) && fail "$prefix: marked done but $L_OPEN acceptance criteria are unticked"
    (( ${#L_EVIDENCE[@]} == 0 )) && fail "$prefix: marked done but has no Evidence entries"
    local entry file name
    for entry in "${L_EVIDENCE[@]}"; do
      file="${entry%%::*}"
      name="${entry#*::}"
      if [[ "$entry" != *"::"* || -z "$file" || -z "$name" ]]; then
        fail "$prefix: evidence '$entry' must look like 'path/to/file::test name'"
      elif [[ ! -f "$file" ]]; then
        fail "$prefix: evidence file not found: $file"
      elif ! grep -qF -- "$name" "$file"; then
        fail "$prefix: test '$name' not found in $file"
      fi
    done
  fi

  [[ "$L_STATUS" == "in-progress" ]] && L_IN_PROGRESS=$((L_IN_PROGRESS + 1))
  return 0
}

check_ledger() {
  step "Feature ledger (FEATURES.md)"
  if [[ ! -f FEATURES.md ]]; then
    fail "FEATURES.md is missing"
    return
  fi

  local before=${#FAILURES[@]} line section="" in_fence=0 count=0
  L_ID=""; L_STATUS=""; L_OPEN=0; L_CLOSED=0; L_EVIDENCE=(); L_IN_PROGRESS=0

  while IFS= read -r line || [[ -n "$line" ]]; do
    line="${line%$'\r'}"
    if [[ "$line" =~ ^\`\`\` ]]; then in_fence=$((1 - in_fence)); continue; fi
    (( in_fence )) && continue

    if [[ "$line" =~ ^##[[:space:]]+(F-[0-9]+): ]]; then
      ledger_flush
      L_ID="${BASH_REMATCH[1]}"; L_STATUS=""; L_OPEN=0; L_CLOSED=0; L_EVIDENCE=(); section=""
      count=$((count + 1))
      [[ "$L_ID" =~ ^F-[0-9]{3}$ ]] || fail "$L_ID: IDs must be F- followed by three digits"
      continue
    fi
    if [[ "$line" =~ ^##?[[:space:]] ]]; then   # any other heading ends the current entry
      ledger_flush; L_ID=""; section=""; continue
    fi
    [[ -z "$L_ID" ]] && continue

    if   [[ "$line" =~ ^-[[:space:]]+Status:[[:space:]]*([A-Za-z-]*) ]]; then L_STATUS="${BASH_REMATCH[1]}"; section=""
    elif [[ "$line" =~ ^-[[:space:]]+Acceptance: ]]; then section="acceptance"
    elif [[ "$line" =~ ^-[[:space:]]+Evidence: ]];   then section="evidence"
    elif [[ "$line" =~ ^-[[:space:]] ]];             then section=""
    elif [[ "$section" == "acceptance" && "$line" =~ ^[[:space:]]+-[[:space:]]+\[[[:space:]]\] ]]; then L_OPEN=$((L_OPEN + 1))
    elif [[ "$section" == "acceptance" && "$line" =~ ^[[:space:]]+-[[:space:]]+\[[xX]\] ]];    then L_CLOSED=$((L_CLOSED + 1))
    elif [[ "$section" == "evidence" && "$line" =~ ^[[:space:]]+-[[:space:]]+test:[[:space:]]*(.+)$ ]]; then
      local ev="${BASH_REMATCH[1]}"
      L_EVIDENCE+=("${ev%"${ev##*[![:space:]]}"}")   # trim trailing whitespace
    fi
  done < FEATURES.md
  ledger_flush

  if (( count == 0 )); then
    fail "no feature entries found in FEATURES.md"
  fi
  if (( L_IN_PROGRESS > 2 )); then
    warn "$L_IN_PROGRESS features are in-progress (limit is 2). Finish one before starting another."
  fi
  (( ${#FAILURES[@]} == before )) && ok "$count features, ledger is consistent"
}

# ---------------------------------------------------------------------------
# 2. Code markers: unfinished work must be tied to an open feature
# ---------------------------------------------------------------------------
check_markers() {
  step "Code markers (TODO, NotImplemented)"
  local before=${#FAILURES[@]} files="$TMP_DIR/code-files"
  { source_files src "$CODE_EXT"; source_files tests "$CODE_EXT"; source_files web/src "$CODE_EXT"; } > "$files"

  if [[ ! -s "$files" ]]; then
    ok "no source files yet"
    return
  fi

  local hits="$TMP_DIR/markers"
  # Bare markers without a feature reference.
  xargs -d '\n' grep -HnE '\b(TODO|FIXME|HACK|XXX)\b' < "$files" 2>/dev/null \
    | grep -vE '\b(TODO|FIXME|HACK|XXX)\(F-[0-9]{3}\)' > "$hits" || true
  if [[ -s "$hits" ]]; then
    fail "markers without a feature ID (use TODO(F-xxx)):"
    head -n 20 "$hits" | indent
  fi

  # Not-implemented stubs must name a feature.
  xargs -d '\n' grep -HnE 'NotImplementedException|not implemented' < "$files" 2>/dev/null \
    | grep -vE 'F-[0-9]{3}' > "$hits" || true
  if [[ -s "$hits" ]]; then
    fail "not-implemented stubs without a feature ID:"
    head -n 20 "$hits" | indent
  fi

  # Every referenced feature must exist and still be open.
  local refs="$TMP_DIR/refs" ref status
  xargs -d '\n' grep -HnE '(TODO|FIXME|HACK|XXX)\(F-[0-9]{3}\)|NotImplemented[A-Za-z]*.*F-[0-9]{3}|not implemented.*F-[0-9]{3}' \
    < "$files" 2>/dev/null > "$refs" || true
  while IFS= read -r hit; do
    for ref in $(grep -oE 'F-[0-9]{3}' <<< "$hit" | sort -u); do
      status="${FEATURE_STATUS[$ref]:-missing}"
      if [[ "$status" == "missing" ]]; then
        fail "$ref is referenced in code but not in FEATURES.md: ${hit%%:*}"
      elif [[ "$status" == "done" ]]; then
        fail "$ref is done but code still has unfinished work: $(cut -d: -f1,2 <<< "$hit")"
      fi
    done
  done < "$refs"

  (( ${#FAILURES[@]} == before )) && ok "all markers point to open features"
}

# ---------------------------------------------------------------------------
# 3. Security patterns and secrets
# ---------------------------------------------------------------------------
# rule <dir> <ext regex> <pattern> <message> [allowed file regex]
rule() {
  local dir="$1" ext="$2" pattern="$3" message="$4" allowed="${5:-}"
  local hits="$TMP_DIR/rule-hits"
  source_files "$dir" "$ext" | { [[ -n "$allowed" ]] && grep -vE "$allowed" || cat; } \
    | xargs -d '\n' -r grep -HnE -- "$pattern" 2>/dev/null > "$hits" || true
  if [[ -s "$hits" ]]; then
    fail "$message"
    head -n 10 "$hits" | indent
  fi
}

check_security() {
  step "Security patterns"
  local before=${#FAILURES[@]}

  # Backend
  rule src '\.cs$' 'DangerousAcceptAnyServerCertificateValidator' \
       "TLS validation must never be disabled"
  rule src '\.cs$' 'ServerCertificateCustomValidationCallback' \
       "custom certificate validation only in AdoPulse.AzureDevOps/Http/TlsValidation.cs" \
       'src/AdoPulse\.AzureDevOps/Http/TlsValidation\.cs$'
  rule src '\.cs$' '\b(FromSqlRaw|ExecuteSqlRaw|ExecuteSqlRawAsync|SqlQueryRaw)\b' \
       "raw SQL APIs are banned; use FromSql/ExecuteSql with interpolation (parameterized)"
  rule src '\.cs$' '\bBinaryFormatter\b|\bTypeNameHandling\.(All|Auto|Objects)\b' \
       "unsafe deserialization"
  rule src '\.cs$' 'AllowAnyOrigin\(\)' \
       "CORS must list explicit origins"
  rule src '\.cs$' '\bProcess\.Start\(' \
       "the app must not start processes"
  # Anonymous endpoints: the health probes, the web app's index.html fallback (F-064, ADR 0007), and the
  # LocalAccounts sign-in endpoint (F-027) only.
  rule src '\.cs$' '\[AllowAnonymous\]|\.AllowAnonymous\(\)' \
       "anonymous endpoints only for health probes (AdoPulse.Api/Health/, AdoPulse.MockAdo/Health/), the web app fallback (AdoPulse.Api/Hosting/WebAppHosting.cs), and sign-in (AdoPulse.Api/Auth/LocalAccounts/AuthEndpoints.cs)" \
       'src/AdoPulse\.(Api|MockAdo)/Health/|src/AdoPulse\.Api/Hosting/WebAppHosting\.cs$|src/AdoPulse\.Api/Auth/LocalAccounts/AuthEndpoints\.cs$'

  # Frontend
  rule web/src '\.(ts|tsx|js|jsx)$' 'dangerouslySetInnerHTML|\.innerHTML[[:space:]]*=|\beval\(|new Function\(' \
       "unsafe HTML or dynamic code in the frontend"
  rule web/src '\.(ts|tsx|js|jsx)$' '\b(localStorage|sessionStorage)\b' \
       "browser storage only through web/src/lib/preferences.ts (UI preferences, never tokens)" \
       'web/src/lib/preferences\.ts$'
  rule web/src '\.(ts|tsx|js|jsx|css)$' 'https?://(fonts\.googleapis|fonts\.gstatic|cdn\.|cdnjs|unpkg|jsdelivr)' \
       "no CDN or external font references: the app must run air-gapped"
  rule web '\.html$' '<script[^>]*>[^<]' \
       "no inline scripts (breaks the CSP)"

  (( ${#FAILURES[@]} == before )) && ok "no banned patterns"
}

check_secrets() {
  step "Secrets"
  local before=${#FAILURES[@]}

  if git rev-parse --is-inside-work-tree >/dev/null 2>&1; then
    local envs
    envs="$(git ls-files | grep -E '(^|/)\.env(\.|$)' | grep -vE '\.env\.example$' || true)"
    [[ -n "$envs" ]] && { fail ".env files must not be committed:"; printf '%s\n' "$envs" | indent; }
  fi

  if have gitleaks; then
    run "gitleaks" gitleaks detect --no-banner --redact --source . || true
    # History alone misses what is not committed yet: also scan the working tree, exactly the files git would
    # commit (tracked, plus new files that are not ignored), so local ignored files such as data/keys are left out.
    if git rev-parse --is-inside-work-tree >/dev/null 2>&1; then
      local tree="$TMP_DIR/worktree"
      mkdir -p "$tree"
      git ls-files -z --cached --others --exclude-standard \
        | xargs -0 -r sh -c 'for file; do [ -f "$file" ] && cp --parents -- "$file" "$0"; done' "$tree"
      run "gitleaks (uncommitted files)" gitleaks dir --no-banner --redact "$tree" || true
    fi
  else
    warn "gitleaks not installed; using the basic pattern scan (install gitleaks for real coverage)"
    local hits="$TMP_DIR/secret-hits"
    {
      source_files . '\.(cs|ts|tsx|js|json|ya?ml|config|xml|env|ps1|sh|md|props)$'
    } | grep -vE '(^|/)(node_modules|bin|obj|dist)/|package-lock\.json$|packages\.lock\.json$' \
      | xargs -d '\n' -r grep -HnIE \
          -e '-----BEGIN [A-Z ]*PRIVATE KEY-----' \
          -e '(AccountKey|SharedAccessSignature|client_secret)=[^;<"[:space:]]{8,}' \
          -e '(password|pwd|passwd|secret|token|api[_-]?key|pat)"?[[:space:]]*[:=][[:space:]]*"[^"$<{][^"]{7,}"' \
          -e '\b[a-z2-7]{52}\b' \
          2>/dev/null \
      | grep -viE 'verify\.sh:|example|placeholder|redacted|changeme|<[a-z-]+>' > "$hits" || true
    if [[ -s "$hits" ]]; then
      fail "possible secrets found:"
      head -n 10 "$hits" | indent
    fi
  fi

  (( ${#FAILURES[@]} == before )) && ok "no secrets detected"
}

# ---------------------------------------------------------------------------
# 4. Backend
# ---------------------------------------------------------------------------
check_backend() {
  step "Backend (.NET)"
  local sln
  sln="$(find . -maxdepth 1 \( -name '*.sln' -o -name '*.slnx' \) | head -n 1)"
  if [[ -z "$sln" ]]; then
    warn "no solution file yet, skipping backend (expected until F-001)"
    return
  fi
  if ! have dotnet; then
    fail "dotnet SDK not found"
    return
  fi

  run "restore (locked mode)" dotnet restore "$sln" --locked-mode --nologo -v q || return
  run "format" dotnet format "$sln" --verify-no-changes --no-restore -v q || true
  run "build, warnings as errors" dotnet build "$sln" -c Release --no-restore -warnaserror --nologo -v q || return
  # F-024: the build rewrites the OpenAPI document.
  generated_unchanged "OpenAPI document up to date" src/AdoPulse.Api/openapi/v1.json "Build the API (dotnet build)"

  if [[ "$MODE" == "quick" ]]; then
    run_tests "unit tests" dotnet test "$sln" -c Release --no-build --nologo -v q --logger "console;verbosity=minimal" --filter "Category!=Integration" || true
  else
    run_tests "all tests" dotnet test "$sln" -c Release --no-build --nologo -v q --logger "console;verbosity=minimal" || true
  fi

  if [[ "$MODE" == "full" && "$OFFLINE" != "1" ]]; then
    local out="$TMP_DIR/vuln.txt"
    if dotnet list "$sln" package --vulnerable --include-transitive >"$out" 2>&1; then
      if grep -q 'has the following vulnerable packages' "$out"; then
        fail "vulnerable NuGet packages:"
        grep -E '^\s+>' "$out" | head -n 20 | indent
      else
        ok "no known vulnerable NuGet packages"
      fi
    else
      warn "could not check NuGet vulnerabilities (no feed access?). Use --offline to skip."
    fi
  fi
}

# ---------------------------------------------------------------------------
# 5. Frontend
# ---------------------------------------------------------------------------
check_frontend() {
  step "Frontend (web)"
  if [[ ! -f web/package.json ]]; then
    warn "web/package.json not found, skipping frontend (expected until F-002)"
    return
  fi
  if ! have npm; then fail "npm not found"; return; fi
  if [[ ! -f web/package-lock.json ]]; then fail "web/package-lock.json is missing: commit the lockfile"; return; fi
  # Check for an actual install: in the dev container web/node_modules always exists as a volume mount point.
  if [[ ! -f web/node_modules/.package-lock.json ]]; then fail "web/node_modules is not installed. Run: npm --prefix web ci"; return; fi

  # F-024: the API types are generated from the committed OpenAPI document.
  if run "generate API types" npm --prefix web run --silent generate:api; then
    generated_unchanged "API types up to date" web/src/lib/api-types.ts "Run npm --prefix web run generate:api"
  fi
  run "lint" npm --prefix web run --silent lint || true
  run "typecheck" npm --prefix web run --silent typecheck || true
  run_tests "frontend tests" npm --prefix web test --silent || true

  if [[ "$MODE" == "full" ]]; then
    run "production build" npm --prefix web run --silent build || true
    if [[ "$OFFLINE" != "1" ]]; then
      run "npm audit (prod deps, high+)" npm --prefix web audit --omit=dev --audit-level=high || true
    fi
  fi
}

# ---------------------------------------------------------------------------
# 6. Required docs
# ---------------------------------------------------------------------------
check_docs() {
  step "Required docs"
  local before=${#FAILURES[@]} doc
  for doc in CLAUDE.md AGENTS.md FEATURES.md docs/ARCHITECTURE.md docs/SECURITY.md docs/MOCK-ADO.md docs/CONVENTIONS.md; do
    [[ -s "$doc" ]] || fail "missing or empty: $doc"
  done
  (( ${#FAILURES[@]} == before )) && ok "all required docs present"
}

# ---------------------------------------------------------------------------
# 7. Install packages (F-064, F-082; full mode)
# ---------------------------------------------------------------------------
check_package() {
  step "Install packages"
  # Each target in deploy/package-targets: its script builds artifacts/AdoPulse-<target>.zip and checks its
  # contents (for IIS, deploy/iis/package-tool.cs), then the folder it staged is scanned for secrets.
  local target script staged
  while read -r -u 3 target script staged; do
    [[ -z "$target" || "$target" == \#* ]] && continue
    run "build and check the $target package" "./$script" || continue
    if have gitleaks; then
      run "gitleaks ($target package)" gitleaks dir --no-banner --redact "$staged" || true
    fi
  done 3< deploy/package-targets
}

# ---------------------------------------------------------------------------
printf '%sverify.sh%s  mode=%s offline=%s\n' "$BOLD" "$RESET" "$MODE" "$OFFLINE"

check_docs
check_ledger
check_markers
check_security
check_secrets
check_backend
[[ "$MODE" == "full" ]] && check_frontend
[[ "$MODE" == "full" ]] && check_package

printf '\n%s==> Summary%s\n' "$BOLD" "$RESET"
if (( ${#WARNINGS[@]} > 0 )); then
  printf '    %s%d warning(s)%s\n' "$YELLOW" "${#WARNINGS[@]}" "$RESET"
fi
if (( ${#FAILURES[@]} > 0 )); then
  printf '    %s%d check(s) failed:%s\n' "$RED" "${#FAILURES[@]}" "$RESET"
  printf '      - %s\n' "${FAILURES[@]}"
  printf '\n    %sNOT VERIFIED.%s Do not mark any feature done.\n' "$RED" "$RESET"
  exit 1
fi
printf '    %sVERIFIED%s (%s mode)\n' "$GREEN" "$RESET" "$MODE"
[[ "$MODE" == "quick" ]] && printf '    Quick mode is not enough to mark a feature done. Run ./verify.sh\n'
exit 0
