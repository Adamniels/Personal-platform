#!/usr/bin/env bash
# Offline tests for run-kind.sh: the event, the head and the base in the environment, `full` or
# `scoped` out.
# Run: bash scripts/ci/run-kind.test.sh
set -uo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
pass=0
fail=0
failed_here=0

# check <expected> <event> <head ref> <base ref>: one run of the script, the refs through the
# environment, as ci.yml passes them.
check() {
  local want="$1" got rc
  got="$(env -i PATH="$PATH" EVENT="$2" HEAD_REF="$3" BASE_REF="$4" bash "$here/run-kind.sh" 2>&1)"; rc=$?
  if [ "$rc" != 0 ] || [ "$got" != "$want" ]; then
    echo "     event=[$2] head=[$3] base=[$4]: expected $want, got rc=$rc out=[$got]"
    failed_here=1
  fi
}

# case_end <name>: reports the checks since the last case_end as one case.
case_end() {
  if [ "$failed_here" = 0 ]; then
    echo "ok   $1"; pass=$((pass + 1))
  else
    echo "FAIL $1"; fail=$((fail + 1))
  fi
  failed_here=0
}

check full pull_request feature-599 main
check full pull_request feature-599-faster-checks-that-only-run-what-a-chang main
check full pull_request feature-7-x main
case_end "a feature into main is a full run"

check scoped pull_request devflow/619-a-whole-feature-runs-everything-before-i main
check scoped pull_request devflow/619-a-whole-feature-runs-everything-before-i feature-599-faster-checks
check scoped pull_request fix-the-readme main
check scoped pull_request feature-599 feature-598
check scoped pull_request feature-599-faster feature-599
check scoped pull_request feature-599 release
case_end "a card is a scoped run"

# A name like a feature's that Dev flow never makes is a branch made by hand.
check scoped pull_request feature- main
check scoped pull_request feature-abc main
check scoped pull_request feature-599- main
check scoped pull_request my-feature-599 main
check scoped pull_request feature-599x main
check scoped pull_request feature-599-Faster main
check scoped pull_request feature-599--faster main
check scoped pull_request "feature-599
main" main
check scoped pull_request feature-599 "main
x"
case_end "a name only like a feature's is a scoped run"

check scoped push "" ""
case_end "a push is a scoped run"

check full workflow_dispatch "" ""
check full schedule "" ""
check full pull_request_target feature-599 main
check full "" "" ""
case_end "a run by hand is a full run"

# What cannot be read is full: a pull request without its head or its base.
check full pull_request "" main
check full pull_request feature-599 ""
case_end "a pull request without its refs is a full run"

# The head's name never reaches the script's text: one that would run a command when pasted into
# it is only a name.
marker="$(mktemp -u)"
check scoped pull_request "\$(touch $marker)" main
check scoped pull_request "'; touch $marker; '" main
if [ -e "$marker" ]; then
  rm -f "$marker"
  echo "     a command in the head's name ran"
  failed_here=1
fi
case_end "a head's name is never run"

echo "$pass passed, $fail failed"
[ "$fail" -eq 0 ]
