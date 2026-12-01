#!/usr/bin/env bash
# Checks the local development stack end to end (F-020, F-027). Run inside the dev container:
#
#   docker compose -f compose.dev.yaml run --rm -T dev bash tests/devenv/dev-stack-check.sh
#   docker compose -f compose.dev.yaml run --rm -T dev bash tests/devenv/dev-stack-check.sh --local-accounts
#
# Starts scripts/dev-stack.sh (passing the option on), then talks to the API only through the web
# dev server's /api proxy, as the browser does. Exit 0 when every test passes.

# Only in the dev container (F-004): it starts its own stack there, with the pinned Node. On the host nothing is
# listening and every check fails for no reason in the code, as happened twice.
if [[ "${ADOPULSE_DEV_CONTAINER:-}" != "1" ]]; then
  echo "dev-stack-check.sh runs only inside the dev container (stop the preview first; it uses ports 5173 and 5080). Use:" >&2
  echo "  docker compose -f compose.dev.yaml run --rm -T dev bash tests/devenv/dev-stack-check.sh $*" >&2
  exit 2
fi

set -uo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../.."

WEB="http://127.0.0.1:5173"
OUT="$(mktemp)"
JAR="$(mktemp)"
FAILED=0
LOCAL_ACCOUNTS=0
[[ "${1:-}" == "--local-accounts" ]] && LOCAL_ACCOUNTS=1

# The check runs on its own throwaway database, so it never adds connections to the preview's
# database (src/AdoPulse.Api/data/adopulse.db), where their one-time tokens would fail every run.
export ConnectionStrings__AdoPulse="Data Source=$(mktemp -d)/adopulse-check.db"
# F-044: the work items job may run once before Test connection records whether Analytics is there (that
# run uses the scan, as approved); a short interval lets the next run, after the probe, use Analytics in time.
export Collector__Jobs__WorkItems__IntervalSeconds=20
# F-042: likewise, flaky tests need the probe's analytics result, so the tests job runs often here too.
export Collector__Jobs__Tests__IntervalSeconds=20
# F-041: the attachments job runs often here too, so attachments the mock adds are read in time.
export Collector__Jobs__Attachments__IntervalSeconds=20
export Collector__Jobs__Platform__IntervalSeconds=10
export Collector__Jobs__Usage__IntervalSeconds=20
# F-076: the inventory's first run comes before Test connection and is skipped; a short interval runs it again in time.
export Collector__Jobs__Inventory__IntervalSeconds=20
# A known mock admin key lets checks move the simulated time on (F-032).
export MOCK_ADMIN_KEY="local-admin-check-$(head -c 6 /dev/urandom | od -An -tx1 | tr -d ' 
')"
./scripts/dev-stack.sh "$@" > "$OUT" 2>&1 &
STACK=$!
cleanup() { kill "$STACK" 2>/dev/null; pkill -f "AdoPulse.(Api|MockAdo)" 2>/dev/null; pkill -f vite 2>/dev/null; rm -f "$OUT" "$OUT.body" "$JAR"; }
trap cleanup EXIT

for _ in $(seq 1 180); do
  curl -fs -o /dev/null "$WEB/" && break
  sleep 1
done

check() { if "$@"; then echo "ok   $1"; else echo "FAIL $1"; FAILED=1; fi; }

# Requests carry the session cookie (LocalAccounts) through the jar.
api() { curl -sS -b "$JAR" -c "$JAR" "$@"; }

test_web_app_is_served() {
  curl -fsS "$WEB/" | grep -q '<div id="root"></div>'
}

test_api_answers_through_the_proxy_as_the_dev_user() {
  api -f "$WEB/api/me" | grep -q '"roles":\["Viewer","Operator","Admin"\]'
}

test_a_connection_to_the_mock_can_be_added_and_listed() {
  local pat base name status
  pat="$(sed -n 's/^ *Token *//p' "$OUT" | head -n 1)"
  base="$(sed -n 's/^ *Base URL *//p' "$OUT" | head -n 1)"
  [[ -n "$pat" && -n "$base" ]] || return 1
  # The dev database outlives the stack, so each run adds a profile under a name of its own.
  name="Local mock check $(date +%s)-$RANDOM"
  status="$(api -o "$OUT.body" -w '%{http_code}' -X POST "$WEB/api/admin/connections" \
    -H 'Content-Type: application/json' -H 'X-AdoPulse-Request: 1' \
    -d "{\"name\":\"$name\",\"kind\":\"Server\",\"baseUrl\":\"$base\",\"collections\":[\"DefaultCollection\"],\"apiVersion\":\"7.0\",\"authMode\":\"Pat\",\"secret\":\"$pat\"}")"
  if [[ "$status" != 201 ]]; then echo "     POST returned $status: $(cat "$OUT.body")"; return 1; fi
  CONNECTION_ID="$(sed -n 's/.*"id":"\([0-9a-f-]*\)".*/\1/p' "$OUT.body")"
  api -f "$WEB/api/connections" | grep -q "\"name\":\"$name\""
}

# F-021: the API's typed client reaches the real mock and the probe finds both areas.
test_test_connection_reaches_the_mock() {
  [[ -n "${CONNECTION_ID:-}" ]] || return 1
  local result
  result="$(api -fsS -X POST "$WEB/api/admin/connections/$CONNECTION_ID/test" -H 'X-AdoPulse-Request: 1')" || return 1
  if ! { echo "$result" | grep -q '"succeeded":true' && echo "$result" | grep -q 'Connected. 7 of 7 areas available.'; }; then
    echo "     test returned: $result"
    return 1
  fi
}

# F-023: the in-process collector collects the mock's 18 agents (12 Windows, 6 Linux) for the new connection.
test_the_collector_collects_the_mock_agents() {
  [[ -n "${CONNECTION_ID:-}" ]] || return 1
  local entry=""
  for _ in $(seq 1 90); do
    entry="$(api -fsS "$WEB/api/collector/status" | sed 's/},{/}\n{/g' | grep "\"profileId\":\"$CONNECTION_ID\"")"
    echo "$entry" | grep -q '"state":"ok"' && break
    sleep 1
  done
  if ! { echo "$entry" | grep -q '"state":"ok"' && echo "$entry" | grep -q '"itemCount":18'; }; then
    echo "     status: $entry"
    return 1
  fi
}

# F-030: the agents board's data, through the proxy as the browser reads it: the mock's 2 pools with
# 18 agents, and (once the simulation has run some jobs) agents with a current or last job.
test_the_agents_board_shows_the_mock_pools_and_jobs() {
  [[ -n "${CONNECTION_ID:-}" ]] || return 1
  local pools total pool_ids id found=""
  pools="$(api -fsS "$WEB/api/ops/pools?connectionId=$CONNECTION_ID")" || return 1
  total="$(echo "$pools" | grep -o '"total":[0-9]*' | cut -d: -f2 | awk '{ sum += $1 } END { print sum + 0 }')"
  pool_ids="$(echo "$pools" | grep -o '"poolId":[0-9]*' | cut -d: -f2)"
  if [[ "$(echo "$pool_ids" | grep -c .)" != 2 || "$total" != 18 ]]; then
    echo "     pools: $pools"
    return 1
  fi
  for _ in $(seq 1 180); do
    for id in $pool_ids; do
      if api -fsS "$WEB/api/ops/pools/$id/agents?connectionId=$CONNECTION_ID" | grep -qE '"(currentJobName|lastJobResult)":"'; then
        found=1
        break 2
      fi
    done
    sleep 1
  done
  [[ -n "$found" ]] || { echo "     no agent had a current or last job within 3 minutes"; return 1; }
}

# F-036: one request lists every agent with its pool.
test_all_agents_come_in_one_request() {
  [[ -n "${CONNECTION_ID:-}" ]] || return 1
  local body count pools
  body="$(api -fsS "$WEB/api/ops/agents?connectionId=$CONNECTION_ID")" || return 1
  count="$(echo "$body" | grep -o '"poolName":' | grep -c .)"
  pools="$(echo "$body" | grep -o '"poolName":"[^"]*"' | sort -u | grep -c .)"
  [[ "$count" == 18 && "$pools" == 2 ]] || { echo "     agents: $count, pools: $pools"; return 1; }
}

# F-031: the queue job reads both mock pools, and job waits arrive as the mock assigns jobs (about 40 an hour).
test_the_queue_shows_the_mock_pools_and_wait_times() {
  [[ -n "${CONNECTION_ID:-}" ]] || return 1
  local queue="" waits="" jobs=0
  for _ in $(seq 1 180); do
    queue="$(api -fsS "$WEB/api/ops/queue?connectionId=$CONNECTION_ID")" || return 1
    waits="$(api -fsS "$WEB/api/ops/queue/waits?connectionId=$CONNECTION_ID&range=1h")" || return 1
    jobs="$(echo "$waits" | grep -o '"jobs":[0-9]*' | head -n 1 | cut -d: -f2)"
    if [[ "$(echo "$queue" | grep -o '"poolId":[0-9]*' | sort -u | grep -c .)" == 2 && "${jobs:-0}" -gt 0 ]]; then
      echo "$waits" | grep -q '"p95Seconds":[0-9]' || { echo "     waits without a p95: $waits"; return 1; }
      return 0
    fi
    sleep 1
  done
  echo "     queue: $queue"
  echo "     waits: ${waits:0:300}"
  return 1
}

# F-032: running pipelines with their stages. Builds start about 40 an hour in the default scenario, so
# the check moves the mock's time on 15 minutes first instead of hoping one is running.
test_running_pipelines_show_mock_builds_with_stages() {
  [[ -n "${CONNECTION_ID:-}" ]] || return 1
  curl -fsS -X POST -H "X-Mock-Admin-Key: $MOCK_ADMIN_KEY" "http://127.0.0.1:5080/_mock/advance?seconds=900" > /dev/null || return 1
  local body=""
  for _ in $(seq 1 180); do
    body="$(api -fsS "$WEB/api/ops/runs/running?connectionId=$CONNECTION_ID")" || return 1
    if echo "$body" | grep -q '"buildId":[0-9]' && echo "$body" | grep -q '"stages":\[{'; then
      echo "$body" | grep -q '"url":"http://127.0.0.1:5080/' || { echo "     run link not built from the base URL: ${body:0:300}"; return 1; }
      return 0
    fi
    sleep 1
  done
  echo "     running: ${body:0:300}"
  return 1
}

# F-040: work item counts by type and state, with categories, from the mock's work items.
test_work_item_counts_come_with_types_and_categories() {
  [[ -n "${CONNECTION_ID:-}" ]] || return 1
  local body=""
  for _ in $(seq 1 180); do
    body="$(api -fsS "$WEB/api/insights/work-items?connectionId=$CONNECTION_ID")" || return 1
    if echo "$body" | grep -q '"complete":true' && echo "$body" | grep -q '"type":"User Story"'       && echo "$body" | grep -q '"category":"Completed"'; then
      return 0
    fi
    sleep 1
  done
  echo "     work items: ${body:0:300}"
  return 1
}

# F-044: with Analytics available on the mock, the counts come from one OData query per project.
test_work_item_counts_come_from_analytics() {
  [[ -n "${CONNECTION_ID:-}" ]] || return 1
  local probe body=""
  probe="$(api -fsS "$WEB/api/admin/connections/$CONNECTION_ID")" || return 1
  echo "$probe" | grep -q '"analytics"' || { echo "     probe did not report analytics: ${probe:0:300}"; return 1; }
  for _ in $(seq 1 180); do
    body="$(api -fsS "$WEB/api/insights/work-items?connectionId=$CONNECTION_ID")" || return 1
    if echo "$body" | grep -q '"source":"analytics"' && echo "$body" | grep -q '"complete":true,"scanned"'; then
      return 0
    fi
    sleep 1
  done
  echo "     work items: ${body:0:300}"
  return 1
}

# F-042: test pass rates from the mock's test runs, and flaky tests from its Analytics.
test_test_pass_rate_and_flaky_tests() {
  [[ -n "${CONNECTION_ID:-}" ]] || return 1
  local body=""
  for _ in $(seq 1 180); do
    body="$(api -fsS "$WEB/api/insights/tests?connectionId=$CONNECTION_ID")" || return 1
    if echo "$body" | grep -q '"passRate":0\.[0-9]' && echo "$body" | grep -q '"available":true,"count":[1-9]'       && echo "$body" | grep -q '"testName":"[A-Za-z]*_[A-Za-z]*_Flaky'; then
      return 0
    fi
    sleep 1
  done
  echo "     tests: ${body:0:400}"
  return 1
}

# F-043: open and completed pull requests from the mock.
test_pull_requests_open_and_completed() {
  [[ -n "${CONNECTION_ID:-}" ]] || return 1
  local body=""
  for _ in $(seq 1 180); do
    body="$(api -fsS "$WEB/api/insights/pull-requests?connectionId=$CONNECTION_ID")" || return 1
    if echo "$body" | grep -q '"open":{"total":[1-9]' && echo "$body" | grep -q '"closed":{"completed":[1-9]'       && echo "$body" | grep -q '"url":"http://127.0.0.1:5080/[^"]*/_git/[^"]*/pullrequest/[0-9]'; then
      return 0
    fi
    sleep 1
  done
  echo "     pull requests: ${body:0:400}"
  return 1
}

# F-041: recently attached files from the mock, at least one of them on a test case. The mock attaches files
# to recent work items as its time passes, so it is moved on until a test case has one.
test_recent_attachments_include_a_test_case() {
  [[ -n "${CONNECTION_ID:-}" ]] || return 1
  local body=""
  for _ in $(seq 1 36); do
    body="$(api -fsS "$WEB/api/insights/attachments?connectionId=$CONNECTION_ID&window=30d")" || return 1
    if echo "$body" | grep -q '"attachments":[1-9]' && echo "$body" | grep -q '"isTestCase":true'       && echo "$body" | grep -q '"url":"http://127.0.0.1:5080/[^"]*/_workitems/edit/[0-9]'; then
      return 0
    fi
    curl -fsS -X POST -H "X-Mock-Admin-Key: $MOCK_ADMIN_KEY" "http://127.0.0.1:5080/_mock/advance?seconds=3600" > /dev/null || return 1
    sleep 5
  done
  echo "     attachments: ${body:0:400}"
  return 1
}

# F-045: the mock's disguised files (an executable named .txt or .log, an archive named .png or .pdf) are flagged.
# The mock's time moves on an hour at a time until one has been attached in the window and inspected.
test_attachments_with_a_name_that_hides_their_content_are_flagged() {
  [[ -n "${CONNECTION_ID:-}" ]] || return 1
  local body=""
  for _ in $(seq 1 60); do
    body="$(api -fsS "$WEB/api/insights/attachments?connectionId=$CONNECTION_ID&window=30d&mismatches=true")" || return 1
    if echo "$body" | grep -q '"mismatches":[1-9]' && echo "$body" | grep -q '"mismatch":"Named \.[a-z]*, but the content is a'; then
      return 0
    fi
    curl -fsS -X POST -H "X-Mock-Admin-Key: $MOCK_ADMIN_KEY" "http://127.0.0.1:5080/_mock/advance?seconds=3600" > /dev/null || return 1
    sleep 5
  done
  echo "     mismatched attachments: ${body:0:400}"
  return 1
}

# F-051: the platform job checks the mock, request times are recorded, and the mock's project stuck in creation shows.
test_platform_health_is_up_with_response_times() {
  [[ -n "${CONNECTION_ID:-}" ]] || return 1
  local body=""
  for _ in $(seq 1 150); do
    body="$(api -fsS "$WEB/api/platform/health?connectionId=$CONNECTION_ID&window=1h")" || return 1
    if echo "$body" | grep -q '"availability":1[,.]' && echo "$body" | grep -q '"p95Ms":[0-9]'       && echo "$body" | grep -q '"name":"Migration Sandbox","state":"createPending"'; then
      return 0
    fi
    sleep 1
  done
  echo "     platform health: ${body:0:400}"
  return 1
}

# F-050: the usage job counts who was active on the mock; counts for everyone, names for the (Admin) dev user.
test_usage_counts_active_people() {
  [[ -n "${CONNECTION_ID:-}" ]] || return 1
  local body="" people=""
  for _ in $(seq 1 120); do
    body="$(api -fsS "$WEB/api/usage?connectionId=$CONNECTION_ID&window=30d")" || return 1
    if echo "$body" | grep -q '"activeLast30Days":[1-9]' && echo "$body" | grep -q '"kind":"push","people":[1-9]'; then
      echo "$body" | grep -q 'Mock User' && { echo "     counts carry a name: ${body:0:300}"; return 1; }
      people="$(api -fsS "$WEB/api/admin/usage/people?connectionId=$CONNECTION_ID&window=30d")" || return 1
      echo "$people" | grep -q '"displayName":"Mock User' || { echo "     people: ${people:0:300}"; return 1; }
      echo "$people" | grep -q '"activityLogUrl":"http://127.0.0.1:5080/_oi/"' || { echo "     activity log link: ${people:0:300}"; return 1; }
      return 0
    fi
    sleep 1
  done
  echo "     usage: ${body:0:400}"
  return 1
}

# F-052: read live from the mock: a project's groups with an AD group, and one person's access with its path.
test_access_shows_a_projects_groups_and_a_persons_reach() {
  [[ -n "${CONNECTION_ID:-}" ]] || return 1
  local project="" search="" id="" person=""
  project="$(api -fsS "$WEB/api/admin/access/project?connectionId=$CONNECTION_ID&project=Platform")" || return 1
  echo "$project" | grep -q '"name":"Contributors"' && echo "$project" | grep -q '"kind":"adGroup"' \
    || { echo "     project access: ${project:0:300}"; return 1; }
  search="$(api -fsS "$WEB/api/admin/access/person?connectionId=$CONNECTION_ID&search=MOCK%5Cuser10")" || return 1
  id="$(echo "$search" | sed -n 's/.*"matches":\[{"id":"\([^"]*\)".*/\1/p')"
  [[ -n "$id" ]] || { echo "     search: ${search:0:300}"; return 1; }
  person="$(api -fsS "$WEB/api/admin/access/person?connectionId=$CONNECTION_ID&id=$id")" || return 1
  echo "$person" | grep -q '"access":"Contributor"' && echo "$person" | grep -q 'App-Devs' \
    || { echo "     person access: ${person:0:300}"; return 1; }
}

# F-060: mark the first pipeline seen as a deployment, then read its DORA figures and the weekly trends.
test_dora_counts_runs_of_a_marked_pipeline() {
  [[ -n "${CONNECTION_ID:-}" ]] || return 1
  local list="" version="" pick="" dora="" trends=""
  for _ in $(seq 1 120); do
    list="$(api -fsS "$WEB/api/admin/trends/deployment-pipelines?connectionId=$CONNECTION_ID")" || return 1
    echo "$list" | grep -q '"definitionId":' && break
    sleep 1
  done
  version="$(echo "$list" | sed -n 's/.*"version":"\([^"]*\)".*/\1/p')"
  pick="$(echo "$list" | sed -n 's/.*"pipelines":\[{"collection":"\([^"]*\)","project":"\([^"]*\)","definitionId":\([0-9]*\).*/{"collection":"\1","project":"\2","definitionId":\3}/p')"
  [[ -n "$version" && -n "$pick" ]] || { echo "     pipelines: ${list:0:300}"; return 1; }
  api -fsS -X PUT -H 'Content-Type: application/json' -H 'X-AdoPulse-Request: 1' \
    -d "{\"version\":\"$version\",\"pipelines\":[$pick]}" "$WEB/api/admin/trends/deployment-pipelines?connectionId=$CONNECTION_ID" > /dev/null || return 1
  dora="$(api -fsS "$WEB/api/insights/dora?connectionId=$CONNECTION_ID&window=90d")" || return 1
  echo "$dora" | grep -q '"status":"ready"' && echo "$dora" | grep -q '"current":{"deployments":[0-9]*,"finishedRuns":[1-9]' \
    && echo "$dora" | grep -q '"changeFailureRate":[0-9]' || { echo "     dora: ${dora:0:300}"; return 1; }
  trends="$(api -fsS "$WEB/api/insights/trends?connectionId=$CONNECTION_ID")" || return 1
  echo "$trends" | grep -q '"deploymentsSetUp":true' || { echo "     trends: ${trends:0:300}"; return 1; }
}

# F-070: the Overview timeline has a point per minute with the mock's agents and running pipelines.
test_the_overview_timeline_has_points_per_minute() {
  [[ -n "${CONNECTION_ID:-}" ]] || return 1
  local body=""
  for _ in $(seq 1 120); do
    body="$(api -fsS "$WEB/api/ops/overview/timeline?connectionId=$CONNECTION_ID&minutes=15")" || return 1
    if echo "$body" | grep -q '"busy":[0-9]' && echo "$body" | grep -q '"running":[0-9]'; then
      [[ "$(echo "$body" | grep -o '"minute":' | wc -l)" -eq 15 ]] || { echo "     not 15 points: ${body:0:300}"; return 1; }
      return 0
    fi
    sleep 1
  done
  echo "     timeline: ${body:0:300}"
  return 1
}

# F-061: the evaluator (every 60 seconds) opens an in-app alert for the mock's failed runs in the last hour.
test_failed_runs_open_an_in_app_alert() {
  [[ -n "${CONNECTION_ID:-}" ]] || return 1
  local body=""
  for _ in $(seq 1 240); do
    body="$(api -fsS "$WEB/api/alerts?connectionId=$CONNECTION_ID&state=open")" || return 1
    if echo "$body" | grep -q '"condition":"failedRuns","rule":"Failed runs","subject":"Pipeline runs","summary":"[1-9][0-9]* failed run'; then
      return 0
    fi
    sleep 1
  done
  echo "     alerts: ${body:0:300}"
  return 1
}

# F-068: an Admin maps the mock's "Test" environments to Staging, and they then count in the Staging tier.
test_a_mapped_environment_name_moves_into_its_tier() {
  [[ -n "${CONNECTION_ID:-}" ]] || return 1
  local list="" version="" staging=""
  for _ in $(seq 1 180); do
    list="$(api -fsS "$WEB/api/admin/environments/tiers?connectionId=$CONNECTION_ID")" || return 1
    echo "$list" | grep -q '"name":"Test","tier":"Test"' && break
    sleep 1
  done
  version="$(echo "$list" | sed -n 's/.*"version":"\([^"]*\)".*/\1/p')"
  [[ -n "$version" ]] && echo "$list" | grep -q '"name":"Test"' || { echo "     tiers: ${list:0:300}"; return 1; }
  api -fsS -X PUT -H 'Content-Type: application/json' -H 'X-AdoPulse-Request: 1' \
    -d "{\"version\":\"$version\",\"names\":[{\"name\":\"Test\",\"tier\":\"Staging\"}]}" \
    "$WEB/api/admin/environments/tiers?connectionId=$CONNECTION_ID" > /dev/null || return 1
  staging="$(api -fsS "$WEB/api/insights/environments?connectionId=$CONNECTION_ID&tier=Staging")" || return 1
  echo "$staging" | grep -q '"name":"Test","deployments":[0-9]*,' \
    && echo "$staging" | grep -q '"tiers":\[{"tier":"Staging","environments":[1-9]' \
    || { echo "     staging: ${staging:0:300}"; return 1; }
}

# F-076: the inventory job reads the mock's projects, pipelines, repositories, and test cases, and the Overview's
# inventory counts them with the figures from data already collected.
test_the_inventory_counts_projects_pipelines_and_repositories() {
  [[ -n "${CONNECTION_ID:-}" ]] || return 1
  local body=""
  for _ in $(seq 1 180); do
    body="$(api -fsS "$WEB/api/ops/overview/inventory?connectionId=$CONNECTION_ID")" || return 1
    if echo "$body" | grep -q '"teamProjects":{"status":"ready","asOf":"[^"]*","value":[1-9]'       && echo "$body" | grep -q '"buildPipelines":{"status":"ready","asOf":"[^"]*","value":[1-9]'       && echo "$body" | grep -q '"repositories":{"status":"ready","asOf":"[^"]*","value":[1-9]'       && echo "$body" | grep -q '"agents":{"status":"ready","asOf":"[^"]*","value":[1-9]'; then
      echo "$body" | grep -q '"activeTeamProjects":{"status":"ready"' || { echo "     no active projects: ${body:0:300}"; return 1; }
      return 0
    fi
    sleep 1
  done
  echo "     inventory: ${body:0:400}"
  return 1
}

# F-037: the Overview counts the mock's queue, agents, running pipelines, and results, with its four health checks.
test_the_overview_shows_the_flow_and_health_checks() {
  [[ -n "${CONNECTION_ID:-}" ]] || return 1
  local body=""
  for _ in $(seq 1 180); do
    body="$(api -fsS "$WEB/api/ops/overview?connectionId=$CONNECTION_ID")" || return 1
    if echo "$body" | grep -q '"agents":{"status":"ready","asOf":"[^"]*","online":[1-9]'       && echo "$body" | grep -q '"running":{"status":"ready"'       && echo "$body" | grep -q '"results":{"status":"ready"'; then
      for check in idleAgents waitP95 failedRuns collector; do
        echo "$body" | grep -q "\"id\":\"$check\"" || { echo "     no $check check: ${body:0:300}"; return 1; }
      done
      return 0
    fi
    sleep 1
  done
  echo "     overview: ${body:0:300}"
  return 1
}

# F-067: deployments per environment, from the mock's Dev, Test, and Production YAML environments and the
# classic release pipeline of its second project (Payments), whose stages come in their order.
test_environments_count_deployments_per_environment() {
  [[ -n "${CONNECTION_ID:-}" ]] || return 1
  local body="" release=""
  for _ in $(seq 1 180); do
    body="$(api -fsS "$WEB/api/insights/environments?connectionId=$CONNECTION_ID")" || return 1
    release="$(api -fsS "$WEB/api/insights/environments?connectionId=$CONNECTION_ID&kind=release")" || return 1
    if echo "$body" | grep -q '"name":"Dev","environments":[1-9][0-9]*,"deployments":[1-9]'       && echo "$release" | grep -q '"kind":"release","pipeline":"Payments Release","orderFromNames":false,"stages":\[{[^]]*"name":"Dev"'       && echo "$release" | grep -q '"kind":"release","environmentId":[0-9]*,"name":"Production","deployments":[1-9]'; then
      echo "$body" | grep -q '"lastDeployment":{"finishTime":"' || { echo "     no last deployment: ${body:0:300}"; return 1; }
      return 0
    fi
    sleep 1
  done
  echo "     environments: ${body:0:300}"
  echo "     classic release: ${release:0:300}"
  return 1
}

# F-033: failed runs with the task they failed at, from the mock's failed builds.
test_failed_runs_come_with_their_failing_task() {
  [[ -n "${CONNECTION_ID:-}" ]] || return 1
  local body=""
  for _ in $(seq 1 180); do
    body="$(api -fsS "$WEB/api/ops/runs/failed?connectionId=$CONNECTION_ID&window=7d")" || return 1
    if echo "$body" | grep -q '"details":"read"' && echo "$body" | grep -q '"failedTask":"[A-Za-z]'; then
      echo "$body" | grep -q '"url":"http://127.0.0.1:5080/' || { echo "     run link not built from the base URL: ${body:0:300}"; return 1; }
      return 0
    fi
    sleep 1
  done
  echo "     failed runs: ${body:0:300}"
  return 1
}

# F-026: the live hub negotiates through the web dev server's proxy, which also forwards its WebSocket, and a
# finished collector run reaches a browser that follows the connection as a dataChanged message.
test_the_live_hub_works_through_the_proxy() {
  [[ -n "${CONNECTION_ID:-}" ]] || return 1
  local negotiation status cookie=""
  negotiation="$(api -fsS -X POST "$WEB/hubs/live/negotiate?negotiateVersion=1" -H 'X-AdoPulse-Request: 1')" || return 1
  echo "$negotiation" | grep -q '"connectionToken":"' || { echo "     negotiate: ${negotiation:0:300}"; return 1; }
  status="$(api -o /dev/null -w '%{http_code}' -X POST "$WEB/hubs/live/negotiate?negotiateVersion=1")"
  [[ "$status" == 400 ]] || { echo "     negotiate without the antiforgery header returned $status"; return 1; }
  if (( LOCAL_ACCOUNTS )); then
    cookie="$(awk '$6 ~ /AdoPulse/ { printf "%s=%s", $6, $7 }' "$JAR")"
  fi
  node tests/devenv/live-hub-check.mjs "$WEB" "$CONNECTION_ID" "$cookie"
}

test_the_mock_accepts_the_printed_token() {
  local pat
  pat="$(sed -n 's/^ *Token *//p' "$OUT" | head -n 1)"
  curl -fsS -u ":$pat" "http://127.0.0.1:5080/DefaultCollection/_apis/projects?api-version=7.0" | grep -q '"count":'
}

test_without_a_session_the_api_asks_for_sign_in() {
  curl -sS "$WEB/api/me" | grep -q 'urn:adopulse:problem:sign-in-required'
}

test_the_printed_admin_signs_in_through_the_proxy() {
  local line user password status
  line="$(sed -n 's/^ *Sign-in: *sign in as //p' "$OUT" | head -n 1)"
  user="${line%% with password *}"
  password="${line##* with password }"
  [[ -n "$user" && -n "$password" && "$user" != "$line" ]] || return 1
  status="$(api -o /dev/null -w '%{http_code}' -X POST "$WEB/api/auth/sign-in" \
    -H 'Content-Type: application/json' -H 'X-AdoPulse-Request: 1' \
    -d "{\"username\":\"$user\",\"password\":\"$password\"}")"
  [[ "$status" == 204 ]] || { echo "     sign-in returned $status"; return 1; }
  api -f "$WEB/api/me" | grep -q "\"name\":\"$user\""
}

check test_web_app_is_served
if (( LOCAL_ACCOUNTS )); then
  check test_without_a_session_the_api_asks_for_sign_in
  check test_the_printed_admin_signs_in_through_the_proxy
else
  check test_api_answers_through_the_proxy_as_the_dev_user
fi
check test_a_connection_to_the_mock_can_be_added_and_listed
check test_test_connection_reaches_the_mock
check test_the_collector_collects_the_mock_agents
check test_the_agents_board_shows_the_mock_pools_and_jobs
check test_all_agents_come_in_one_request
check test_the_queue_shows_the_mock_pools_and_wait_times
check test_running_pipelines_show_mock_builds_with_stages
check test_work_item_counts_come_with_types_and_categories
check test_failed_runs_come_with_their_failing_task
check test_work_item_counts_come_from_analytics
check test_test_pass_rate_and_flaky_tests
check test_pull_requests_open_and_completed
check test_recent_attachments_include_a_test_case
check test_attachments_with_a_name_that_hides_their_content_are_flagged
check test_platform_health_is_up_with_response_times
check test_usage_counts_active_people
check test_access_shows_a_projects_groups_and_a_persons_reach
check test_dora_counts_runs_of_a_marked_pipeline
check test_environments_count_deployments_per_environment
check test_the_overview_shows_the_flow_and_health_checks
check test_the_inventory_counts_projects_pipelines_and_repositories
check test_a_mapped_environment_name_moves_into_its_tier
check test_failed_runs_open_an_in_app_alert
check test_the_overview_timeline_has_points_per_minute
check test_the_live_hub_works_through_the_proxy
check test_the_mock_accepts_the_printed_token

if (( FAILED )); then
  echo; echo "Stack output:"; tail -n 40 "$OUT"
  exit 1
fi
echo; echo "dev stack checks passed"
