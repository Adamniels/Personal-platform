#!/usr/bin/env bash
# Offline tests for release-agent.sh, the release program. It runs a copy of the program in a fake
# clone, with its folder a temporary one, and fake `git`, `date`, `bash`, `curl` and `sleep` first
# on PATH: `bash` answers for release.sh, from settings the test gives it, and runs anything else
# with the real bash, so no test touches a remote, Docker, the notification service or the hosted
# copy.
# Run: bash scripts/deploy/release-agent.test.sh
# Written for bash 3.2, the one macOS ships.
set -uo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
root="$(cd "$here/../.." && pwd -P)"
real_bash="$(command -v bash)"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
pass=0
fail=0

ok() { echo "ok   $1"; pass=$((pass + 1)); }
bad() { echo "FAIL $1"; [ -n "${2:-}" ] && printf '     %s\n' "$2"; fail=$((fail + 1)); }

MAIN=1111111111111111111111111111111111111111
PREV=2222222222222222222222222222222222222222
RUN=3333333333333333333333333333333333333333
OLD=4444444444444444444444444444444444444444
M1=aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa
M2=bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb
NOW=2026-12-31T10:00:00Z

# --- The fakes. -----------------------------------------------------------------------------------
#
# Each appends a line to $FAKE_LOG.
#
# git: `fetch` fails with FAKE_FETCH_FAIL set; `rev-parse` answers FAKE_MAIN for origin/main; `log`
# prints $FAKE_DIR/merges, and records the range it was given.
#
# date: prints FAKE_NOW.
#
# bash: for a path ending in release.sh, records the path, its argument, the folder it runs in and
# RELEASE_ROOT, copies the folder's `status` to $FAKE_DIR/status-during, writes the lock's `started`
# and the start time ps gives its `pid` to $FAKE_DIR/lock-during, prints FAKE_OUTPUT, writes
# the commit to the clone's infra/hosted/.release when FAKE_EXIT is 0 and FAKE_NO_RECORD is unset,
# and exits FAKE_EXIT. Anything else it records and runs with the real bash.
mkdir -p "$tmp/bin"
cat > "$tmp/bin/git" << 'EOF'
#!/usr/bin/env bash
echo "git $* (in $(pwd))" >> "$FAKE_LOG"
case "$*" in
  "fetch "*)
    [ -n "${FAKE_FETCH_FAIL:-}" ] && { echo "fatal: unable to access the remote" >&2; exit 128; }
    exit 0 ;;
  "rev-parse --verify --quiet origin/main^{commit}") echo "$FAKE_MAIN" ;;
  "log "*) cat "$FAKE_DIR/merges" 2> /dev/null ;;
esac
exit 0
EOF
cat > "$tmp/bin/date" << 'EOF'
#!/bin/sh
echo "$FAKE_NOW"
EOF
cat > "$tmp/bin/bash" << EOF
#!$real_bash
case "\${1:-}" in
  */release.sh)
    echo "release.sh \$1 \$2 in \$(pwd -P) RELEASE_ROOT=\${RELEASE_ROOT:-}" >> "\$FAKE_LOG"
    cp "\$PLATFORM_RELEASES_DIR/status" "\$FAKE_DIR/status-during" 2> /dev/null
    lock="\$PLATFORM_RELEASES_DIR/running.lock"
    { cat "\$lock/started"; ps -o lstart= -p "\$(cat "\$lock/pid")"; } > "\$FAKE_DIR/lock-during" 2> /dev/null
    printf '%b' "\${FAKE_OUTPUT:-}"
    if [ "\${FAKE_EXIT:-0}" = 0 ] && [ -z "\${FAKE_NO_RECORD:-}" ]; then
      echo "\$2" > "\$PLATFORM_CLONE/infra/hosted/.release"
    fi
    exit "\${FAKE_EXIT:-0}" ;;
esac
echo "bash \$*" >> "\$FAKE_LOG"
exec "$real_bash" "\$@"
EOF
# curl: the notification service. Records its argument list in $FAKE_DIR/curl-args, the config it
# reads on standard input in $FAKE_DIR/curl-config, and `curl <method> <url> <data>` in $FAKE_LOG.
# Its first FAKE_CURL_DOWN calls find nothing listening, as while the platform restarts, and answer
# 000 with exit 7, and the calls FAKE_CURL_LOST numbers, such as "2 4", time out, exit 28, as when
# an answer is lost. Any other answers FAKE_CURL_CODE, or 204 for the groups and 202 for a
# notification. At each notification it copies the folder's `status` and `history` to
# $FAKE_DIR/status-told and history-told, and says in $FAKE_DIR/lock-told whether the lock was
# there.
cat > "$tmp/bin/curl" << 'EOF'
#!/usr/bin/env bash
printf '%s\n' "$*" >> "$FAKE_DIR/curl-args"
method="" url="" data="" config=""
while [ "$#" -gt 0 ]; do
  case "$1" in
    --request) method="$2"; shift ;;
    --data) data="$2"; shift ;;
    --config) config="$2"; shift ;;
    --header | --output | --write-out | --max-time) shift ;;
    -*) ;;
    *) url="$1" ;;
  esac
  shift
done
[ "$config" = - ] && cat >> "$FAKE_DIR/curl-config"
n=$(($(cat "$FAKE_DIR/curl-count" 2> /dev/null || echo 0) + 1))
echo "$n" > "$FAKE_DIR/curl-count"
echo "curl $method $url $data" >> "$FAKE_LOG"
case " ${FAKE_CURL_LOST:-} " in
  *" $n "*)
    printf 000
    exit 28 ;;
esac
if [ "$n" -le "${FAKE_CURL_DOWN:-0}" ]; then
  printf '000'
  exit 7
fi
code="${FAKE_CURL_CODE:-204}"
case "$url" in
  */notifications)
    cp "$PLATFORM_RELEASES_DIR/status" "$FAKE_DIR/status-told"
    cp "$PLATFORM_RELEASES_DIR/history" "$FAKE_DIR/history-told"
    if [ -e "$PLATFORM_RELEASES_DIR/running.lock" ]; then echo held; else echo gone; fi > "$FAKE_DIR/lock-told"
    code="${FAKE_CURL_CODE:-202}" ;;
esac
printf '%s' "$code"
EOF
# sleep: records how long it was asked to, and returns at once.
cat > "$tmp/bin/sleep" << 'EOF'
#!/bin/sh
echo "sleep $*" >> "$FAKE_LOG"
EOF
chmod +x "$tmp/bin/git" "$tmp/bin/date" "$tmp/bin/bash" "$tmp/bin/curl" "$tmp/bin/sleep"

# --- The fake clone and the folder. ---------------------------------------------------------------

clone="$tmp/platform"
dir="$tmp/platform-releases"
mkdir -p "$clone/scripts/deploy" "$clone/infra/hosted"
cp "$root/scripts/deploy/release-agent.sh" "$root/scripts/deploy/release.sh" "$clone/scripts/deploy/"

OUTPUT_OK="==> 1. Preflight\nrelease: releasing X, after Y\n==> 2. Fetch and choose\nbuilding...\n==> 9. Record\nrelease: released it, running:\ncore Up\n"

reset_state() {
  rm -rf "$dir" "$tmp/log" "$tmp/out" "$tmp/status-during" "$tmp/lock-during" "$tmp/merges" \
    "$tmp"/curl-* "$tmp"/*-told "$clone/infra/hosted/.env"
  mkdir -p "$dir"
  chmod 700 "$dir"
  : > "$tmp/log"
  echo "$RUN" > "$clone/infra/hosted/.release"
  printf '%s released\n' "2026-12-01T10:00:00Z $PREV" "2026-12-02T10:00:00Z $RUN" > "$dir/history"
  printf '%s\n' "$M1 Merge pull request #2 from b" "$M2 Merge pull request #1 from a" > "$tmp/merges"
  unset FAKE_FETCH_FAIL FAKE_OUTPUT FAKE_EXIT FAKE_NO_RECORD FAKE_CURL_DOWN FAKE_CURL_CODE FAKE_CURL_LOST
  export FAKE_OUTPUT="$OUTPUT_OK"
}

# start: one start of the program, from /tmp, its output, the program's log, in $tmp/out.
start() {
  (cd /tmp && FAKE_LOG="$tmp/log" FAKE_DIR="$tmp" FAKE_MAIN="$MAIN" FAKE_NOW="$NOW" \
    PLATFORM_RELEASES_DIR="$dir" PLATFORM_CLONE="$clone" PATH="$tmp/bin:$PATH" \
    "$real_bash" "$clone/scripts/deploy/release-agent.sh" > "$tmp/out" 2>&1)
  rc=$?
}

request() { printf '%s' "$1" > "$dir/request"; }
ran_release() { grep -q '^release.sh ' "$tmp/log"; }
value() { sed -n "s/^$2 //p" "$dir/$1" | head -n 1; }
out() { tr '\n' ' ' < "$tmp/out"; }

# --- every_start_writes_what_can_be_released ------------------------------------------------------

reset_state
start
expected="running $RUN
previous $PREV
main $MAIN
checked $NOW
merge $M1 Merge pull request #2 from b
merge $M2 Merge pull request #1 from a"
if [ "$rc" -eq 0 ] && [ "$(cat "$dir/available" 2> /dev/null)" = "$expected" ] &&
  grep -q "^git fetch --quiet origin main (in $clone)" "$tmp/log" &&
  grep -q "^git log --first-parent --format=%H %s $RUN..origin/main" "$tmp/log" &&
  ! grep -qE '^git (checkout|reset|switch|merge|pull)' "$tmp/log" &&
  [ -z "$(ls -A "$dir" | grep -vxE 'available|history')" ]; then
  ok every_start_writes_what_can_be_released
else
  bad every_start_writes_what_can_be_released "rc=$rc; $(tr '\n' '|' < "$dir/available" 2> /dev/null); $(ls -A "$dir" | tr '\n' ' '); $(out)"
fi

# Written by rename: the file is replaced, never written in place.
reset_state
echo "old" > "$dir/available"
ln "$dir/available" "$tmp/old-available"
start
if [ "$(cat "$tmp/old-available")" = old ] && grep -q "^main $MAIN" "$dir/available"; then
  ok available_is_written_by_rename
else
  bad available_is_written_by_rename "$(cat "$tmp/old-available")"
fi
rm -f "$tmp/old-available"

# The log says what started it.
reset_state
start
first="$(head -n 1 "$tmp/out")"
request "release $MAIN"
FAKE_OUTPUT="" start
second="$(head -n 1 "$tmp/out")"
if [[ "$first" == *"started by the interval"* ]] && [[ "$second" == *"started by a change"* ]]; then
  ok the_log_says_what_started_it
else
  bad the_log_says_what_started_it "$first / $second"
fi

# --- a_failed_fetch_keeps_what_was_there ----------------------------------------------------------

reset_state
echo "main $OLD" > "$dir/available"
export FAKE_FETCH_FAIL=1
start
if [ "$(cat "$dir/available")" = "main $OLD" ] && grep -q 'git fetch origin main failed' "$tmp/out" &&
  grep -q 'unable to access the remote' "$tmp/out"; then
  ok a_failed_fetch_keeps_what_was_there
else
  bad a_failed_fetch_keeps_what_was_there "$(cat "$dir/available"); $(out)"
fi

# --- a_release_made_by_hand_is_recorded -----------------------------------------------------------

reset_state
echo "$OLD" > "$clone/infra/hosted/.release"
start
if [ "$(tail -n 1 "$dir/history")" = "$NOW $OLD released" ] && [ "$(value available previous)" = "$RUN" ] &&
  [ "$(value available running)" = "$OLD" ]; then
  ok a_release_made_by_hand_is_recorded
else
  bad a_release_made_by_hand_is_recorded "$(tr '\n' '|' < "$dir/history"); $(tr '\n' '|' < "$dir/available")"
fi
start
if [ "$(grep -c "$OLD" "$dir/history")" -eq 1 ]; then
  ok a_release_made_by_hand_is_recorded_once
else
  bad a_release_made_by_hand_is_recorded_once "$(tr '\n' '|' < "$dir/history")"
fi

# --- a_malformed_request_runs_nothing -------------------------------------------------------------

missed=""
for text in "" "release" "release $MAIN extra" "release ${MAIN}1" "release 111111111111" \
  "release $(echo "$MAIN" | tr 1 A)" "Release $MAIN" "release  $MAIN" "release $MAIN
release $MAIN" "release main" "release --upload-pack=evil"; do
  reset_state
  request "$text"
  start
  if ran_release || [ -e "$dir/request" ] || [ "$(value status state)" != failed ] ||
    ! grep -q "^message .*not 'release <commit>'" "$dir/status"; then
    missed="$missed [$text]"
  fi
done
reset_state
mkdir "$dir/request"
start
if ran_release || [ -e "$dir/request" ] || [ "$(value status state)" != failed ]; then missed="$missed [a folder]"; fi
reset_state
head -c 5000 /dev/zero | tr '\0' x > "$dir/request"
start
if ran_release || [ -e "$dir/request" ] || [ "$(value status state)" != failed ]; then missed="$missed [a large file]"; fi
if [ -z "$missed" ]; then
  ok a_malformed_request_runs_nothing
else
  bad a_malformed_request_runs_nothing "not refused:$missed"
fi

# --- the_previous_release_can_be_released_again ---------------------------------------------------

reset_state
request "release $PREV"
start
if ran_release && [ "$(value status state)" = released ] && [ "$(value status commit)" = "$PREV" ]; then
  ok the_previous_release_can_be_released_again
else
  bad the_previous_release_can_be_released_again "$(tr '\n' '|' < "$dir/status" 2> /dev/null); $(out)"
fi

missed=""
for c in "$OLD" "$RUN" "$M2"; do
  reset_state
  request "release $c"
  start
  if ran_release || [ -e "$dir/request" ] || [ "$(value status state)" != failed ] ||
    ! grep -q "^message $c is neither the newest main, $MAIN, nor the previous release, $PREV" "$dir/status"; then
    missed="$missed $c"
  fi
done
if [ -z "$missed" ]; then
  ok any_other_commit_is_refused
else
  bad any_other_commit_is_refused "not refused:$missed; $(tr '\n' '|' < "$dir/status")"
fi

# --- two_starts_never_release_twice ---------------------------------------------------------------

reset_state
sleep 30 &
holder=$!
mkdir "$dir/running.lock"
ps -o lstart= -p "$holder" > "$dir/running.lock/started"
echo "$holder" > "$dir/running.lock/pid"
printf 'state running\ncommit %s\n' "$MAIN" > "$dir/status"
echo "main $OLD" > "$dir/available"
request "release $MAIN"
before="$(cd "$dir" && ls -A | sort | tr '\n' ' ')"
start
after="$(cd "$dir" && ls -A | sort | tr '\n' ' ')"
if [ -s "$dir/running.lock/started" ] && ! ran_release && ! grep -q '^git ' "$tmp/log" && [ "$before" = "$after" ] &&
  [ "$(cat "$dir/running.lock/pid")" = "$holder" ] && [ "$(value status state)" = running ] &&
  [ "$(cat "$dir/available")" = "main $OLD" ] && [ "$(cat "$dir/request")" = "release $MAIN" ] &&
  grep -q "a release runs, as process $holder" "$tmp/out"; then
  ok two_starts_never_release_twice
else
  bad two_starts_never_release_twice "$before / $after; $(out)"
fi

# A lock from before `started` was recorded, with only `pid`, is judged by kill -0 alone, so a
# release running while the change lands is left alone. The same live holder is used.
reset_state
mkdir "$dir/running.lock"
echo "$holder" > "$dir/running.lock/pid"
printf 'state running\ncommit %s\n' "$MAIN" > "$dir/status"
request "release $MAIN"
start
if ! ran_release && [ "$(cat "$dir/running.lock/pid")" = "$holder" ] && [ ! -e "$dir/running.lock/started" ] &&
  [ "$(value status state)" = running ] && [ "$(cat "$dir/request")" = "release $MAIN" ] &&
  grep -q "a release runs, as process $holder" "$tmp/out"; then
  ok a_lock_without_a_start_time_is_judged_by_its_pid
else
  bad a_lock_without_a_start_time_is_judged_by_its_pid "$(out)"
fi

# A lock whose pid now names another live process, one started at another time, as after a
# restart reuses the pid, is taken over like one whose process is gone.
reset_state
mkdir "$dir/running.lock"
echo "Mon Jan  1 00:00:00 2024" > "$dir/running.lock/started"
echo "$holder" > "$dir/running.lock/pid"
printf 'state running\ncommit %s\nstep 3. Build\nstarted 2026-12-30T10:00:00Z\n' "$MAIN" > "$dir/status"
start
if [ ! -e "$dir/running.lock" ] && kill -0 "$holder" 2> /dev/null && [ "$(value status state)" = failed ] &&
  [ "$(value status message)" = "the release program stopped during the release; read ~/Library/Logs/platform-release.log and 'Releasing' in infra/hosted/README.md" ] &&
  [ "$(value status commit)" = "$MAIN" ] && [ "$(tail -n 1 "$dir/history")" = "$NOW $MAIN failed" ] &&
  grep -q "^main $MAIN" "$dir/available" && grep -q "took over the lock of process $holder" "$tmp/out"; then
  ok a_lock_whose_pid_is_reused_is_taken_over
else
  bad a_lock_whose_pid_is_reused_is_taken_over "$(tr '\n' '|' < "$dir/status"); $(out)"
fi
kill "$holder" 2> /dev/null
wait "$holder" 2> /dev/null

# A lock whose process is gone is taken over, and its release said to have stopped.
reset_state
"$real_bash" -c 'exit 0' &
gone=$!
wait "$gone"
mkdir "$dir/running.lock"
echo "$gone" > "$dir/running.lock/pid"
printf 'state running\ncommit %s\nstep 3. Build\nstarted 2026-12-30T10:00:00Z\n' "$MAIN" > "$dir/status"
start
if [ ! -e "$dir/running.lock" ] && [ "$(value status state)" = failed ] &&
  [ "$(value status message)" = "the release program stopped during the release; read ~/Library/Logs/platform-release.log and 'Releasing' in infra/hosted/README.md" ] &&
  [ "$(value status commit)" = "$MAIN" ] && [ "$(tail -n 1 "$dir/history")" = "$NOW $MAIN failed" ] &&
  grep -q "^main $MAIN" "$dir/available" && grep -q "took over the lock of process $gone" "$tmp/out"; then
  ok a_lock_whose_process_is_gone_is_taken_over
else
  bad a_lock_whose_process_is_gone_is_taken_over "$(tr '\n' '|' < "$dir/status"); $(out)"
fi

# No lock while status says running: the program stopped during it, as after a restart.
reset_state
printf 'state running\ncommit %s\n' "$MAIN" > "$dir/status"
start
if [ "$(value status state)" = failed ] && [ "$(tail -n 1 "$dir/history")" = "$NOW $MAIN failed" ]; then
  ok a_status_left_running_says_failed
else
  bad a_status_left_running_says_failed "$(tr '\n' '|' < "$dir/status")"
fi

# --- a_request_runs_the_release_and_records_it ----------------------------------------------------

reset_state
request "release $MAIN"
start
during="$(cat "$tmp/status-during" 2> /dev/null)"
call="$(grep '^release.sh ' "$tmp/log")"
path="${call#release.sh }"
path="${path%% *}"
expected_status="state released
commit $MAIN
step 9. Record
started $NOW
ended $NOW
exit 0
message released it, running:"
if [ "$rc" -eq 0 ] && [ -n "$call" ] &&
  [ "$call" = "release.sh $path $MAIN in $(cd "$clone" && pwd -P) RELEASE_ROOT=$clone" ] &&
  [[ "$path" != "$clone"* ]] && [ ! -e "$path" ] &&
  grep -qE "^bash .*/release-agent.sh --run $MAIN " "$tmp/log" &&
  ! grep -qE "^bash $clone/scripts/deploy/release-agent.sh --run" "$tmp/log" &&
  [[ "$during" == *"state running"* ]] && [[ "$during" == *"commit $MAIN"* ]] &&
  [ "$(cat "$dir/status")" = "$expected_status" ] &&
  [ "$(cat "$dir/log")" = "$(printf '%b' "$OUTPUT_OK" | sed '$!b')" ] &&
  [ "$(tail -n 1 "$dir/history")" = "$NOW $MAIN released" ] && [ ! -e "$dir/request" ] &&
  [ ! -e "$dir/running.lock" ] && [ "$(value available running)" = "$MAIN" ] &&
  [ "$(value available previous)" = "$RUN" ] && [ -z "$(ls -A "$dir" | grep '^\.tmp')" ]; then
  ok a_request_runs_the_release_and_records_it
else
  bad a_request_runs_the_release_and_records_it "call: $call; during: $(echo "$during" | tr '\n' '|'); status: $(tr '\n' '|' < "$dir/status" 2> /dev/null); $(out)"
fi

# The lock a release runs under names its process and the start time ps gives that process.
lock_started="$(sed -n 1p "$tmp/lock-during" 2> /dev/null)"
if [ -n "$lock_started" ] && [ "$(sed -n 2p "$tmp/lock-during")" = "$lock_started" ]; then
  ok a_release_holds_the_lock_with_its_start_time
else
  bad a_release_holds_the_lock_with_its_start_time "$(tr '\n' '|' < "$tmp/lock-during" 2> /dev/null)"
fi

# --- a_failed_release_says_so ---------------------------------------------------------------------

reset_state
request "release $MAIN"
FAKE_EXIT=1 FAKE_OUTPUT="==> 1. Preflight\n==> 3. Build, as x\nrelease: the build failed\nrelease: nothing was started or stopped: the containers that were serving still are\n" start
if [ "$(value status state)" = failed ] && [ "$(value status exit)" = 1 ] &&
  [ "$(value status step)" = "3. Build, as x" ] &&
  [ "$(value status message)" = "nothing was started or stopped: the containers that were serving still are" ] &&
  [ "$(tail -n 1 "$dir/history")" = "$NOW $MAIN failed" ] && [ "$(value available running)" = "$RUN" ] &&
  [ ! -e "$dir/running.lock" ]; then
  ok a_failed_release_says_so
else
  bad a_failed_release_says_so "$(tr '\n' '|' < "$dir/status")"
fi

reset_state
request "release $MAIN"
FAKE_EXIT=1 FAKE_OUTPUT="==> 8. Health\nrelease: the release did not answer: rolling back\nrelease: rolled back: $RUN is serving again, and $MAIN is not recorded as released\n" start
if [ "$(value status state)" = rolled_back ] && [ "$(value status exit)" = 1 ] &&
  [ "$(value status message)" = "rolled back: $RUN is serving again, and $MAIN is not recorded as released" ] &&
  [ "$(tail -n 1 "$dir/history")" = "$NOW $MAIN rolled_back" ]; then
  ok a_release_that_rolled_back_says_rolled_back
else
  bad a_release_that_rolled_back_says_rolled_back "$(tr '\n' '|' < "$dir/status")"
fi

reset_state
request "release $MAIN"
FAKE_EXIT=1 FAKE_OUTPUT="release: rolled back to $RUN, but the previous release did not answer either; read the logs:\nrelease:   docker compose logs\n" start
if [ "$(value status state)" = failed ]; then
  ok a_rollback_that_did_not_answer_is_failed
else
  bad a_rollback_that_did_not_answer_is_failed "$(tr '\n' '|' < "$dir/status")"
fi

reset_state
request "release $MAIN"
FAKE_NO_RECORD=1 start
if [ "$(value status state)" = failed ] && grep -q '^message .*does not name' "$dir/status"; then
  ok a_release_that_recorded_nothing_is_failed
else
  bad a_release_that_recorded_nothing_is_failed "$(tr '\n' '|' < "$dir/status")"
fi

# --- a_release_that_ended_is_told -----------------------------------------------------------------
#
# The key is in the clone's infra/hosted/.env, with the lines around it a real one has.

KEY=ntf_0123456789abcdef0123456789abcdef0123456789abcdef
SHORT="${MAIN:0:12}"
GROUPS_JSON='{"name": "Platform", "groups": [{"key": "release", "name": "Releases", "description": "When a release you asked for has ended", "on_by_default": true}]}'

# with_key [<more lines>]: the clone's .env with the release program's key.
with_key() {
  printf 'NOTIFICATIONS_KEY_BACKUP=ntf_ffffffffffffffffffffffffffffffffffffffffffffffff\nNOTIFICATIONS_KEY_RELEASE=%s\n%s' \
    "$KEY" "${1:-}" > "$clone/infra/hosted/.env"
}

# notification <title> <body>: the JSON a release that ended sends.
notification() {
  printf '{"id": "%s-%s", "group": "release", "to": "everyone", "title": "%s", "body": "%s", "path": "/settings/release"}' \
    "$MAIN" "$NOW" "$1" "$2"
}

# calls: the curl lines of the fake log, joined by |.
calls() { grep '^curl ' "$tmp/log" | tr '\n' '|'; }

ROLLED_BACK_OUTPUT="==> 8. Health\nrelease: rolled back: $RUN is serving again, and $MAIN is not recorded as released\n"
FAILED_OUTPUT="==> 3. Build, as x\nrelease: the build failed\n"
missed=""
for ending in released rolled_back failed; do
  reset_state
  with_key
  request "release $MAIN"
  case "$ending" in
    released)
      start
      want="$(notification Released "$SHORT is running.")" ;;
    rolled_back)
      FAKE_EXIT=1 FAKE_OUTPUT="$ROLLED_BACK_OUTPUT" start
      want="$(notification "Release rolled back" "$SHORT did not answer, so the previous release runs again. The release page says why.")" ;;
    failed)
      FAKE_EXIT=1 FAKE_OUTPUT="$FAILED_OUTPUT" start
      want="$(notification "Release failed" "$SHORT was not released. The release page says why.")" ;;
  esac
  base=http://127.0.0.1:9080/notifications/api/source
  expected="curl PUT $base/groups $GROUPS_JSON|curl POST $base/notifications $want|"
  if [ "$(value status state)" != "$ending" ] || [ "$(calls)" != "$expected" ] ||
    [ "$(cat "$tmp/status-told" 2> /dev/null)" != "$(cat "$dir/status")" ] ||
    [ "$(cat "$tmp/history-told" 2> /dev/null)" != "$(cat "$dir/history")" ] ||
    [ "$(tail -n 1 "$tmp/history-told" 2> /dev/null)" != "$NOW $MAIN $ending" ] ||
    [ "$(cat "$tmp/lock-told" 2> /dev/null)" != gone ] || [ -e "$dir/running.lock" ] ||
    ! grep -q "told the owner: .*, $SHORT" "$tmp/out"; then
    missed="$missed [$ending: $(calls); lock $(cat "$tmp/lock-told" 2> /dev/null); $(out)]"
  fi
done
if [ -z "$missed" ]; then
  ok a_release_that_ended_is_told
else
  bad a_release_that_ended_is_told "$missed"
fi

# The address is HOSTED_HTTP_BIND's when it is set, and the loopback when it is every interface.
missed=""
for bind in "100.64.0.1:9443 http://100.64.0.1:9443" "0.0.0.0:9081 http://127.0.0.1:9081" \
  "'127.0.0.1:9082' http://127.0.0.1:9082" "9083 http://127.0.0.1:9083"; do
  reset_state
  with_key "HOSTED_HTTP_BIND=${bind% *}
"
  request "release $MAIN"
  start
  if ! grep -q "^curl POST ${bind#* }/notifications/api/source/notifications " "$tmp/log"; then
    missed="$missed [$bind: $(calls)]"
  fi
done
if [ -z "$missed" ]; then
  ok a_release_is_told_at_the_proxys_published_address
else
  bad a_release_is_told_at_the_proxys_published_address "$missed"
fi

# --- a_release_is_told_when_the_service_answers_again ---------------------------------------------

reset_state
with_key
request "release $MAIN"
FAKE_CURL_DOWN=2 FAKE_CURL_LOST=4 start
posts="$(grep '^curl POST ' "$tmp/log" | sort -u)"
if [ "$(grep -c "^curl " "$tmp/log")" -eq 6 ] && [ "$(grep -c '^curl POST ' "$tmp/log")" -eq 2 ] &&
  [ "$(echo "$posts" | wc -l | tr -d ' ')" -eq 1 ] && [[ "$posts" == *"\"id\": \"$MAIN-$NOW\""* ]] &&
  [ "$(grep -c '^sleep 10$' "$tmp/log")" -eq 3 ] && [ "$(value status state)" = released ] &&
  grep -q "told the owner: Released, $SHORT" "$tmp/out"; then
  ok a_release_is_told_when_the_service_answers_again
else
  bad a_release_is_told_when_the_service_answers_again "$(calls); $(grep -c '^sleep' "$tmp/log") sleeps; $(out)"
fi

# With the platform down all along it gives up after 6 tries, 10 seconds apart, each at most 5.
reset_state
with_key
request "release $MAIN"
FAKE_CURL_DOWN=99 start
if [ "$(grep -c '^curl PUT ' "$tmp/log")" -eq 6 ] && ! grep -q '^curl POST ' "$tmp/log" &&
  [ "$(grep -c '^sleep 10$' "$tmp/log")" -eq 5 ] && [ "$(grep -c -- '--max-time 5 ' "$tmp/curl-args")" -eq 6 ] &&
  grep -q "did not take the group after 6 tries.*the owner is not told" "$tmp/out"; then
  ok a_release_gives_up_telling_after_six_tries
else
  bad a_release_gives_up_telling_after_six_tries "$(calls); $(out)"
fi

# --- a_release_ends_the_same_when_it_cannot_be_told -----------------------------------------------

missed=""
for ending in released rolled_back failed; do
  output="$OUTPUT_OK" code=0
  [ "$ending" = rolled_back ] && output="$ROLLED_BACK_OUTPUT" code=1
  [ "$ending" = failed ] && output="$FAILED_OUTPUT" code=1
  reset_state
  request "release $MAIN"
  FAKE_EXIT=$code FAKE_OUTPUT="$output" start
  told_rc=$rc told_status="$(cat "$dir/status")" told_history="$(cat "$dir/history")"
  for down in nothing-listens 500; do
    reset_state
    with_key
    request "release $MAIN"
    if [ "$down" = 500 ]; then
      FAKE_CURL_CODE=500 FAKE_EXIT=$code FAKE_OUTPUT="$output" start
    else
      FAKE_CURL_DOWN=99 FAKE_EXIT=$code FAKE_OUTPUT="$output" start
    fi
    if [ "$rc" -ne "$told_rc" ] || [ "$(cat "$dir/status")" != "$told_status" ] ||
      [ "$(cat "$dir/history")" != "$told_history" ] || [ -e "$dir/running.lock" ] ||
      ! grep -q "the owner is not told how the release ended; the page shows it" "$tmp/out"; then
      missed="$missed [$ending $down: rc $rc, not $told_rc; $(out)]"
    fi
  done
done
if [ -z "$missed" ]; then
  ok a_release_ends_the_same_when_it_cannot_be_told
else
  bad a_release_ends_the_same_when_it_cannot_be_told "$missed"
fi

# A request the service refuses is not tried again.
reset_state
with_key
request "release $MAIN"
FAKE_CURL_CODE=422 start
if [ "$(grep -c '^curl ' "$tmp/log")" -eq 1 ] && ! grep -q '^sleep' "$tmp/log" &&
  [ "$(value status state)" = released ] && grep -q "refused the group with 422" "$tmp/out"; then
  ok a_release_the_service_refuses_is_not_sent_again
else
  bad a_release_the_service_refuses_is_not_sent_again "$(calls); $(out)"
fi

# --- without_a_key_nothing_is_sent ----------------------------------------------------------------

missed=""
for env in "" "NOTIFICATIONS_KEY_RELEASE=
" "NOTIFICATIONS_KEY_RELEASE=ntf_short
" "# NOTIFICATIONS_KEY_RELEASE=$KEY
"; do
  reset_state
  [ -n "$env" ] && printf '%s' "$env" > "$clone/infra/hosted/.env"
  request "release $MAIN"
  start
  if [ -e "$tmp/curl-args" ] || [ "$(value status state)" != released ] ||
    ! grep -q "NOTIFICATIONS_KEY_RELEASE .*, so no notification is sent" "$tmp/out" || grep -q "$KEY" "$tmp/out"; then
    missed="$missed [$env: $(calls); $(out)]"
  fi
done
if [ -z "$missed" ]; then
  ok without_a_key_nothing_is_sent
else
  bad without_a_key_nothing_is_sent "$missed"
fi

# --- the_key_is_in_no_argument_list_and_no_log ----------------------------------------------------

reset_state
with_key
request "release $MAIN"
FAKE_CURL_DOWN=1 start
if [ -s "$tmp/curl-args" ] && ! grep -q "$KEY" "$tmp/curl-args" "$tmp/log" "$tmp/out" &&
  ! grep -rq "$KEY" "$dir" && grep -q -- '--config - ' "$tmp/curl-args" &&
  [ "$(grep -c "^header = \"Authorization: Bearer $KEY\"$" "$tmp/curl-config")" -eq "$(wc -l < "$tmp/curl-args" | tr -d ' ')" ]; then
  ok the_key_is_in_no_argument_list_and_no_log
else
  bad the_key_is_in_no_argument_list_and_no_log "$(out)"
fi

# --- a_refused_request_is_not_told ----------------------------------------------------------------

missed=""
for text in "release main" "release $OLD"; do
  reset_state
  with_key
  request "$text"
  start
  if [ -e "$tmp/curl-args" ] || [ "$(value status state)" != failed ]; then missed="$missed [$text: $(calls)]"; fi
done
# Neither is a start that only looks, nor one that records a release made over SSH with release.sh.
reset_state
with_key
echo "$OLD" > "$clone/infra/hosted/.release"
start
[ -e "$tmp/curl-args" ] && missed="$missed [made by hand: $(calls)]"
if [ -z "$missed" ]; then
  ok a_refused_request_is_not_told
else
  bad a_refused_request_is_not_told "$missed"
fi

# --- the_install_writes_and_loads_the_LaunchAgent -------------------------------------------------
#
# install-release-agent.sh with HOME a temporary folder and a fake `launchctl` that records each
# call, and for bootstrap whether the plist it names exists then; bootstrap fails with
# FAKE_BOOTSTRAP_FAIL set.

cat > "$tmp/bin/launchctl" << 'EOF'
#!/usr/bin/env bash
echo "launchctl $*" >> "$FAKE_LOG"
if [ "$1" = bootstrap ]; then
  [ -f "$3" ] && echo "plist there" >> "$FAKE_LOG"
  [ -n "${FAKE_BOOTSTRAP_FAIL:-}" ] && exit 5
fi
[ "$1" = bootout ] && [ ! -e "$HOME/loaded" ] && exit 3
exit 0
EOF
chmod +x "$tmp/bin/launchctl"
home="$tmp/home"
uid="$(id -u)"

# install_agent <argument>...: install-release-agent.sh from the fake clone, with HOME the
# temporary one and PATH the fakes', its exit code in $rc and its output in $tmp/out.
install_agent() {
  : > "$tmp/log"
  cp "$root/scripts/deploy/install-release-agent.sh" "$clone/scripts/deploy/"
  (cd /tmp && HOME="$home" FAKE_LOG="$tmp/log" PATH="$tmp/bin:$PATH" PLATFORM_CLONE="$clone" \
    "$real_bash" "$clone/scripts/deploy/install-release-agent.sh" "$@" > "$tmp/out" 2>&1)
  rc=$?
}

rm -rf "$home"
mkdir -p "$home"
install_agent install
plist="$home/Library/LaunchAgents/platform.release.plist"
p="$(cat "$plist" 2> /dev/null)"
want=1
for part in \
  "<key>Label</key> <string>platform.release</string>" \
  "<key>ProgramArguments</key> <array> <string>/bin/bash</string> <string>$clone/scripts/deploy/release-agent.sh</string> </array>" \
  "<key>WatchPaths</key> <array> <string>$home/platform-releases/request</string> </array>" \
  "<key>StartInterval</key> <integer>60</integer>" \
  "<key>RunAtLoad</key> <true/>" \
  "<key>PATH</key> <string>$tmp/bin:" \
  "<key>StandardOutPath</key> <string>$home/Library/Logs/platform-release.log</string>" \
  "<key>StandardErrorPath</key> <string>$home/Library/Logs/platform-release.log</string>"; do
  [[ "$(echo "$p" | tr -s ' \n' '  ')" == *"$part"* ]] || {
    want=0
    echo "     missing: $part"
  }
done
mode="$(ls -ld "$home/platform-releases" | cut -c 1-10)"
calls="$(grep -E '^(launchctl|plist)' "$tmp/log" | tr '\n' '|')"
if [ "$rc" -eq 0 ] && [ "$want" -eq 1 ] && [ "$mode" = drwx------ ] && [ -d "$home/Library/Logs" ] &&
  [ "$calls" = "launchctl bootout gui/$uid/platform.release|launchctl bootstrap gui/$uid $plist|plist there|" ]; then
  ok the_install_writes_and_loads_the_LaunchAgent
else
  bad the_install_writes_and_loads_the_LaunchAgent "rc=$rc; mode $mode; calls $calls; $(out)"
fi

# Run again, it replaces the LaunchAgent: unloaded, then loaded from the new file.
touch "$home/loaded"
echo "history line" > "$home/platform-releases/history"
install_agent install
calls="$(grep -E '^(launchctl|plist)' "$tmp/log" | tr '\n' '|')"
if [ "$rc" -eq 0 ] && [ "$calls" = "launchctl bootout gui/$uid/platform.release|launchctl bootstrap gui/$uid $plist|plist there|" ] &&
  [ "$(cat "$home/platform-releases/history")" = "history line" ] && [ -z "$(ls "$home/Library/LaunchAgents" | grep -vx platform.release.plist)" ]; then
  ok installing_again_replaces_the_LaunchAgent
else
  bad installing_again_replaces_the_LaunchAgent "rc=$rc; calls $calls"
fi

FAKE_BOOTSTRAP_FAIL=1 install_agent install
if [ "$rc" -eq 1 ] && grep -q 'launchctl could not load' "$tmp/out"; then
  ok a_LaunchAgent_launchctl_refuses_is_a_failure
else
  bad a_LaunchAgent_launchctl_refuses_is_a_failure "rc=$rc; $(out)"
fi

install_agent uninstall
calls="$(grep -E '^(launchctl|plist)' "$tmp/log" | tr '\n' '|')"
if [ "$rc" -eq 0 ] && [ "$calls" = "launchctl bootout gui/$uid/platform.release|" ] && [ ! -e "$plist" ] &&
  [ -d "$home/platform-releases" ] && [ "$(cat "$home/platform-releases/history")" = "history line" ]; then
  ok uninstall_unloads_and_removes_it_and_leaves_the_folder
else
  bad uninstall_unloads_and_removes_it_and_leaves_the_folder "rc=$rc; calls $calls; $(out)"
fi

rm -f "$home/loaded"
install_agent uninstall
if [ "$rc" -eq 0 ]; then
  ok uninstall_when_nothing_is_installed_succeeds
else
  bad uninstall_when_nothing_is_installed_succeeds "rc=$rc; $(out)"
fi

missed=""
for args in "" "both" "install extra"; do
  # shellcheck disable=SC2086
  install_agent $args
  if [ "$rc" -ne 2 ] || grep -q '^launchctl' "$tmp/log"; then missed="$missed [$args]"; fi
done
mv "$clone/scripts/deploy/release-agent.sh" "$tmp/release-agent.sh.away"
cp "$root/scripts/deploy/install-release-agent.sh" "$clone/scripts/deploy/"
: > "$tmp/log"
(cd /tmp && HOME="$home" FAKE_LOG="$tmp/log" PATH="$tmp/bin:$PATH" PLATFORM_CLONE="$clone" \
  "$real_bash" "$clone/scripts/deploy/install-release-agent.sh" install > "$tmp/out" 2>&1)
rc=$?
mv "$tmp/release-agent.sh.away" "$clone/scripts/deploy/release-agent.sh"
if [ "$rc" -ne 1 ] || grep -q '^launchctl' "$tmp/log"; then missed="$missed [no program in the clone]"; fi
if [ -z "$missed" ]; then
  ok a_wrong_install_loads_nothing
else
  bad a_wrong_install_loads_nothing "loaded or not refused:$missed"
fi

echo "$pass passed, $fail failed"
[ "$fail" -eq 0 ]
