#!/usr/bin/env bash
# Offline tests for nightly.sh: whether a night runs, and the one issue it opens, updates and
# closes. A fake `gh` first on PATH answers from files and keeps what each write sent, and a
# throwaway git repository stands for main, so nothing reaches GitHub.
# Run: bash scripts/ci/nightly.test.sh
set -uo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
script="$here/nightly.sh"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT

pass=0
fail=0
failed_here=0

# The fake gh. It logs each call's arguments, one call a line, to $FAKE/calls, and the body each
# write sends on stdin to $FAKE/write-<n>.json. Reads answer from $FAKE: runs.json, jobs.json,
# issues.json, and log-<job id> for a job's log, failing when the file is missing.
mkdir -p "$tmp/bin"
cat > "$tmp/bin/gh" << 'FAKE'
#!/usr/bin/env bash
printf '%s\n' "$*" >> "$FAKE/calls"
answer() { [ -f "$FAKE/$1" ] && cat "$FAKE/$1"; }
case "$1 $2" in
  "run list") answer runs.json; exit ;;
  "run view") answer jobs.json; exit ;;
esac
if [ "$1" = api ]; then
  case "$*" in
    *"--method POST"* | *"--method PATCH"*)
      n=$(( $(ls "$FAKE" | grep -c '^write-') + 1 ))
      cat > "$FAKE/write-$n.json"
      echo '{"number": 99, "html_url": "https://github.com/o/r/issues/99"}'
      exit 0
      ;;
    *"/actions/jobs/"*"/logs"*)
      all="$*"; id="${all##*/actions/jobs/}"; id="${id%%/*}"
      answer "log-$id"; exit
      ;;
    *"/issues?"*) answer issues.json; exit ;;
  esac
fi
echo "fake gh: unexpected call: $*" >&2
exit 2
FAKE
chmod +x "$tmp/bin/gh"
export PATH="$tmp/bin:$PATH"

# main: the night that passed at $passed, then two merges, then the night that failed at $failed,
# then one more merge at $head.
repo="$tmp/main"
git init -q -b main "$repo"
commit() { git -C "$repo" -c user.name=t -c user.email=t@t commit -q --allow-empty -m "$1"; git -C "$repo" rev-parse HEAD; }
early="$(commit "Merge pull request #500 from o/feature-500-long-ago")"
passed="$(commit "Merge pull request #600 from o/feature-600-the-night-that-passed")"
commit "Merge pull request #633 from o/feature-610-first-since" > /dev/null
failed="$(commit "Merge pull request #640 from o/feature-611-second-since")"
head="$(commit "Merge pull request #650 from o/feature-612-third-since")"

# A fresh fake world for a case.
reset() {
  rm -rf "$tmp/fake"
  mkdir -p "$tmp/fake"
  export FAKE="$tmp/fake"
  : > "$FAKE/calls"
  echo '[]' > "$FAKE/issues.json"
  echo '[]' > "$FAKE/runs.json"
  : > "$tmp/output"
}

# runs <json>: the nightly's runs gh lists, newest first. This run, 7, is always among them, in
# progress, as on GitHub.
runs() {
  printf '%s' "$1" | jq --arg head "$head" \
    '[{databaseId: 7, headSha: $head, status: "in_progress", conclusion: "", createdAt: "2026-12-15T02:17:00Z"}] + .' \
    > "$FAKE/runs.json"
}
night() { # <id> <sha> <conclusion>
  printf '{"databaseId": %s, "headSha": "%s", "status": "completed", "conclusion": "%s", "createdAt": "2026-12-14T02:17:00Z"}' "$1" "$2" "$3"
}

# The jobs of this run: one that passed, two that failed, and the report itself, in progress.
jobs_two_failed() {
  cat > "$FAKE/jobs.json" << 'JSON'
{"jobs": [
  {"databaseId": 11, "name": "landed", "status": "completed", "conclusion": "success", "url": "https://github.com/o/r/actions/runs/7/job/11"},
  {"databaseId": 12, "name": "full / dotnet (devflow) / test", "status": "completed", "conclusion": "failure", "url": "https://github.com/o/r/actions/runs/7/job/12"},
  {"databaseId": 13, "name": "full / e2e / suite", "status": "completed", "conclusion": "failure", "url": "https://github.com/o/r/actions/runs/7/job/13"},
  {"databaseId": 14, "name": "full / web / gate", "status": "completed", "conclusion": "success", "url": "https://github.com/o/r/actions/runs/7/job/14"},
  {"databaseId": 15, "name": "report", "status": "in_progress", "conclusion": null, "url": "https://github.com/o/r/actions/runs/7/job/15"}
]}
JSON
  printf '%s\n' \
    "2026-12-15T02:30:00.0000000Z Building..." \
    "2026-12-15T02:30:01.0000000Z   Failed DevFlow.Tests.MergeCheckTests.Merges_a_card [12 ms]" \
    "2026-12-15T02:30:01.5000000Z   Assert.Equal() Failure" \
    "2026-12-15T02:30:02.0000000Z ##[error]Process completed with exit code 1." > "$FAKE/log-12"
  printf '%s\n' \
    "2026-12-15T02:40:00.0000000Z ============ FAILURES ============" \
    "2026-12-15T02:40:01.0000000Z FAILED tests/test_board.py::test_the_board_opens - AssertionError" \
    "2026-12-15T02:40:02.0000000Z ##[error]Process completed with exit code 1." > "$FAKE/log-13"
  echo "2026-12-15T02:20:00.0000000Z all good" > "$FAKE/log-14"
}

our_issue() { # <last passed>
  jq -n --arg body "<!-- nightly-full-run last-passed=$1 -->
The nightly full run on main failed." \
    '[{number: 41, title: "The nightly full run on main failed", user: {login: "github-actions[bot]"}, body: $body},
      {number: 42, title: "Someone else", user: {login: "someone"}, body: "<!-- nightly-full-run last-passed=none -->"}]' \
    > "$FAKE/issues.json"
}

# decide: nightly.sh decide in main's clone, its GITHUB_OUTPUT kept in $tmp/output.
decide() {
  (cd "$repo" && env REPO=o/r RUN_ID=7 HEAD_SHA="$head" EVENT="${EVENT:-schedule}" \
    GITHUB_OUTPUT="$tmp/output" bash "$script" decide 2>&1)
}
# report <landed result> <run> <full result>
report() {
  (cd "$repo" && env REPO=o/r RUN_ID=7 HEAD_SHA="$head" SERVER_URL=https://github.com OWNER=theowner \
    LANDED_RESULT="$1" RUN="$2" FULL_RESULT="$3" bash "$script" report 2>&1)
}

expect() { # <description> <condition result>
  if [ "$2" != 0 ]; then echo "     $1"; failed_here=1; fi
}
case_end() {
  if [ "$failed_here" = 0 ]; then echo "ok   $1"; pass=$((pass + 1)); else echo "FAIL $1"; fail=$((fail + 1)); fi
  failed_here=0
}
writes() { ls "$FAKE" | grep -c '^write-'; }
calls_matching() { grep -c -- "$1" "$FAKE/calls"; }
body_of() { jq -r .body "$FAKE/write-$1.json"; }

# --- Whether a night runs ----------------------------------------------------------------------

for conclusion in success failure; do
  reset
  runs "[$(night 6 "$head" "$conclusion"), $(night 5 "$passed" success)]"
  out="$(decide)"; rc=$?
  expect "after a night that ended in $conclusion: rc=$rc out=[$out]" "$( [ "$rc" = 0 ] && grep -qi 'nothing to run' <<< "$out"; echo $?)"
  expect "after a night that ended in $conclusion, the output: [$(cat "$tmp/output")]" "$(grep -qx 'run=false' "$tmp/output"; echo $?)"
done
case_end "a night with nothing new runs nothing"

reset
runs "[$(night 6 "$failed" failure)]"
out="$(decide)"; rc=$?
expect "after a merge: rc=$rc out=[$out]" "$( [ "$rc" = 0 ] && grep -q '^runs' <<< "$out"; echo $?)"
expect "after a merge, the output: [$(cat "$tmp/output")]" "$(grep -qx 'run=true' "$tmp/output"; echo $?)"
reset
runs "[]"
out="$(decide)"; rc=$?
expect "with no earlier night: rc=$rc out=[$out]" "$( [ "$rc" = 0 ] && grep -q '^runs' <<< "$out"; echo $?)"
expect "with no earlier night, the output: [$(cat "$tmp/output")]" "$(grep -qx 'run=true' "$tmp/output"; echo $?)"
reset
runs "[$(night 6 "$head" success)]"
out="$(EVENT=workflow_dispatch decide)"; rc=$?
expect "started by hand: rc=$rc out=[$out]" "$( [ "$rc" = 0 ] && grep -qx 'run=true' "$tmp/output"; echo $?)"
case_end "a night after a merge runs"

reset
rm "$FAKE/runs.json"
out="$(decide)"; rc=$?
expect "with runs that cannot be listed: rc=$rc out=[$out] output=[$(cat "$tmp/output")]" "$( [ "$rc" != 0 ] && ! grep -q 'run=false' "$tmp/output"; echo $?)"
case_end "a night that cannot read the earlier ones fails"

# --- The report --------------------------------------------------------------------------------

reset
runs "[$(night 6 "$passed" success)]"
jobs_two_failed
echo '[{"number": 42, "title": "x", "user": {"login": "someone"}, "body": "<!-- nightly-full-run last-passed=none -->"}]' > "$FAKE/issues.json"
out="$(report success true failure)"; rc=$?
expect "rc=$rc out=[$out]" "$( [ "$rc" = 0 ]; echo $?)"
expect "one write, got $(writes)" "$( [ "$(writes)" = 1 ]; echo $?)"
expect "the write opens an issue: $(cat "$FAKE/calls")" "$(grep -q -- '--method POST repos/o/r/issues --input' "$FAKE/calls"; echo $?)"
if [ -f "$FAKE/write-1.json" ]; then
  body="$(body_of 1)"
  expect "the title: $(jq -r .title "$FAKE/write-1.json")" "$( [ "$(jq -r .title "$FAKE/write-1.json")" = "The nightly full run on main failed" ]; echo $?)"
  expect "assigned to the owner: $(jq -c .assignees "$FAKE/write-1.json")" "$( [ "$(jq -c .assignees "$FAKE/write-1.json")" = '["theowner"]' ]; echo $?)"
  expect "no label: $(jq -c .labels "$FAKE/write-1.json")" "$( [ "$(jq -c '.labels // []' "$FAKE/write-1.json")" = '[]' ]; echo $?)"
  expect "the marker first" "$(head -1 <<< "$body" | grep -qx "<!-- nightly-full-run last-passed=$passed -->"; echo $?)"
  for want in \
    "[\`full / dotnet (devflow) / test\`](https://github.com/o/r/actions/runs/7/job/12)" \
    "[\`full / e2e / suite\`](https://github.com/o/r/actions/runs/7/job/13)" \
    "  Failed DevFlow.Tests.MergeCheckTests.Merges_a_card [12 ms]" \
    "FAILED tests/test_board.py::test_the_board_opens - AssertionError" \
    "##[error]Process completed with exit code 1." \
    "https://github.com/o/r/actions/runs/7" \
    "feature-610-first-since" "feature-611-second-since" "feature-612-third-since" \
    "${head:0:12}"; do
    expect "the body has [$want]" "$(grep -qF -- "$want" <<< "$body"; echo $?)"
  done
  for unwanted in "web / gate" "landed" "all good" "2026-12-15T02:30" "feature-600-the-night-that-passed" "feature-500"; do
    expect "the body has not [$unwanted]" "$(! grep -qF -- "$unwanted" <<< "$body"; echo $?)"
  done
fi
case_end "a failure opens one issue"

reset
runs "[$(night 6 "$passed" success)]"
jobs_two_failed
for i in $(seq 1 100); do echo "2026-12-15T02:30:00.0000000Z FAIL case $i"; done > "$FAKE/log-12"
report success true failure > /dev/null
lines="$(body_of 1 | grep -c -e 'FAIL case' -e 'FAILED tests' -e '##\[error\]')"
expect "at most 60 failing lines, got $lines" "$( [ "$lines" -le 60 ] && [ "$lines" -ge 50 ]; echo $?)"
expect "it says how many are left out" "$(body_of 1 | grep -q 'left out'; echo $?)"
case_end "a failure quotes at most 60 lines"

for how in "success true cancelled" "failure _ skipped" "cancelled _ skipped" "success true skipped"; do
  reset
  runs "[$(night 6 "$passed" success)]"
  echo '{"jobs": []}' > "$FAKE/jobs.json"
  read -r landed run full <<< "$how"
  [ "$run" != _ ] || run=""
  report "$landed" "$run" "$full" > /dev/null
  expect "[$how]: one issue opened, calls: $(cat "$FAKE/calls")" "$( [ "$(writes)" = 1 ] && grep -q -- '--method POST repos/o/r/issues --input' "$FAKE/calls"; echo $?)"
done
case_end "a night that was cancelled or could not start is a failure"

reset
runs "[$(night 6 "$failed" failure)]"
jobs_two_failed
our_issue "$passed"
out="$(report success true failure)"; rc=$?
expect "rc=$rc out=[$out]" "$( [ "$rc" = 0 ]; echo $?)"
expect "one write, got $(writes)" "$( [ "$(writes)" = 1 ]; echo $?)"
expect "a comment on 41: $(cat "$FAKE/calls")" "$(grep -q -- '--method POST repos/o/r/issues/41/comments --input' "$FAKE/calls"; echo $?)"
expect "no issue opened" "$(! grep -q -- 'repos/o/r/issues --input' "$FAKE/calls"; echo $?)"
if [ -f "$FAKE/write-1.json" ]; then
  body="$(body_of 1)"
  for want in "full / e2e / suite" "FAILED tests/test_board.py::test_the_board_opens" \
    "https://github.com/o/r/actions/runs/7" "feature-610-first-since" "feature-612-third-since"; do
    expect "the comment has [$want]" "$(grep -qF -- "$want" <<< "$body"; echo $?)"
  done
fi
case_end "a second failure updates the same issue"

reset
runs "[$(night 6 "$failed" failure)]"
our_issue "$passed"
out="$(report success true success)"; rc=$?
expect "rc=$rc out=[$out]" "$( [ "$rc" = 0 ]; echo $?)"
expect "a comment, then the close: $(cat "$FAKE/calls")" "$(grep -q -- '--method POST repos/o/r/issues/41/comments' "$FAKE/calls" && grep -q -- '--method PATCH repos/o/r/issues/41 --input' "$FAKE/calls"; echo $?)"
if [ -f "$FAKE/write-1.json" ] && [ -f "$FAKE/write-2.json" ]; then
  expect "the comment names the commit: $(body_of 1)" "$(body_of 1 | grep -qF -- "$head"; echo $?)"
  expect "closed: $(cat "$FAKE/write-2.json")" "$( [ "$(jq -r .state "$FAKE/write-2.json")" = closed ]; echo $?)"
fi
reset
runs "[$(night 6 "$failed" failure)]"
out="$(report success true success)"; rc=$?
expect "with none open: rc=$rc writes=$(writes)" "$( [ "$rc" = 0 ] && [ "$(writes)" = 0 ]; echo $?)"
reset
our_issue "$passed"
out="$(report success false skipped)"; rc=$?
expect "a night that ran nothing writes nothing: rc=$rc writes=$(writes)" "$( [ "$rc" = 0 ] && [ "$(writes)" = 0 ]; echo $?)"
case_end "a night that passes closes it"

# outside <file> <text>: the lines of a markdown file outside its fenced code blocks, by
# CommonMark's rule: a fence of three or more backticks is closed only by a line of at least as
# many backticks and nothing else.
outside() {
  awk '
    {
      if (open == 0) {
        if (match($0, /^ {0,3}`{3,}/)) { f = substr($0, RSTART, RLENGTH); sub(/^ */, "", f); open = length(f); next }
        print
      } else if (match($0, /^ {0,3}`+[ \t]*$/)) {
        f = $0; gsub(/[^`]/, "", f)
        if (length(f) >= open) open = 0
      }
    }
  ' "$1"
}
reset
runs "[$(night 6 "$passed" success)]"
jobs_two_failed
printf '%s\n' \
  '2026-12-15T02:40:01.0000000Z FAILED tests/test_x.py::test_a - got ```' \
  '2026-12-15T02:40:01.0000000Z ```' \
  '2026-12-15T02:40:01.0000000Z ````````' \
  '2026-12-15T02:40:02.0000000Z FAILED tests/test_x.py::test_b - @someone broke #12 and <!-- nightly-full-run last-passed=none -->' \
  > "$FAKE/log-13"
report success true failure > /dev/null
body_of 1 > "$tmp/body.md"
out_of_fence="$(outside "$tmp/body.md")"
for leak in '@someone' '#12' '#633' '#640' '#650' 'test_b'; do
  expect "[$leak] is outside a code block" "$(! grep -qF -- "$leak" <<< "$out_of_fence"; echo $?)"
done
expect "the line with the fence is quoted whole" "$(grep -qF -- 'FAILED tests/test_x.py::test_a - got ```' "$tmp/body.md"; echo $?)"
expect "the last failing line is quoted too" "$(grep -qF -- '@someone broke #12' "$tmp/body.md"; echo $?)"
expect "no mention or reference outside code at all: [$(grep -E '@[A-Za-z0-9]|#[0-9]' <<< "$out_of_fence")]" "$(! grep -qE '@[A-Za-z0-9]|(^|[^A-Za-z0-9/&])#[0-9]' <<< "$out_of_fence"; echo $?)"
case_end "text from a log stays text"

echo "$pass passed, $fail failed"
[ "$fail" -eq 0 ]
