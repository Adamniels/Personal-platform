#!/usr/bin/env bash
# Offline tests for release-agent.sh, the release program. It runs a copy of the program in a fake
# clone, with its folder a temporary one, and fake `git`, `date` and `bash` first on PATH: `bash`
# answers for release.sh, from settings the test gives it, and runs anything else with the real
# bash, so no test touches a remote, Docker or the hosted copy.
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
chmod +x "$tmp/bin/git" "$tmp/bin/date" "$tmp/bin/bash"

# --- The fake clone and the folder. ---------------------------------------------------------------

clone="$tmp/platform"
dir="$tmp/platform-releases"
mkdir -p "$clone/scripts/deploy" "$clone/infra/hosted"
cp "$root/scripts/deploy/release-agent.sh" "$root/scripts/deploy/release.sh" "$clone/scripts/deploy/"

OUTPUT_OK="==> 1. Preflight\nrelease: releasing X, after Y\n==> 2. Fetch and choose\nbuilding...\n==> 9. Record\nrelease: released it, running:\ncore Up\n"

reset_state() {
  rm -rf "$dir" "$tmp/log" "$tmp/out" "$tmp/status-during" "$tmp/lock-during" "$tmp/merges"
  mkdir -p "$dir"
  chmod 700 "$dir"
  : > "$tmp/log"
  echo "$RUN" > "$clone/infra/hosted/.release"
  printf '%s released\n' "2026-12-01T10:00:00Z $PREV" "2026-12-02T10:00:00Z $RUN" > "$dir/history"
  printf '%s\n' "$M1 Merge pull request #2 from b" "$M2 Merge pull request #1 from a" > "$tmp/merges"
  unset FAKE_FETCH_FAIL FAKE_OUTPUT FAKE_EXIT FAKE_NO_RECORD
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
