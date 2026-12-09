#!/usr/bin/env bash
# Failing tests from a test run's output (F-099), for verify.sh: each failing test with its message and the first
# lines of its stack trace, from `dotnet test` or Vitest output. At most 120 lines, so a run with many failures stays
# readable; prints nothing when it finds no failing test.
#
#   scripts/failing-tests.sh <log>
set -euo pipefail

[[ $# -eq 1 && -f "$1" ]] || { echo "usage: scripts/failing-tests.sh <log>" >&2; exit 2; }

sed 's/\x1b\[[0-9;]*m//g' "$1" | awk '
  # dotnet test: "  Failed <name> [time]", then its "Error Message:" and "Stack Trace:" blocks.
  /^  Failed [^ ]/ { dotnet = 1; stack = 0; print; next }
  dotnet && /^  Stack Trace:/ { stack = 1; lines = 0; print; next }
  dotnet && stack { if (++lines <= 4) { print } else { dotnet = 0; stack = 0 }; next }
  dotnet && /^  (Passed|Skipped) / { dotnet = 0; next }
  dotnet { print; next }
  # Vitest: the "Failed Tests" section, each "FAIL <file> > <test>" with its error and the code it points at.
  /Failed Tests [0-9]/ { vitest = 1; next }
  vitest && /^ *(Test Files|Tests) +[0-9]/ { vitest = 0; next }
  vitest && NF { print }
' | head -n 120
