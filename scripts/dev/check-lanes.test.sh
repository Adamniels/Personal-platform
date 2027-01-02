#!/usr/bin/env bash
# Tests for check-lanes.sh, the lanes of .devflow/check.sh, with fake areas and a fake memory limit.
# Run: bash scripts/dev/check-lanes.test.sh
set -uo pipefail

# The lanes run only on a worker, which is Linux: they need bash 4's BASHPID and flock, which a
# Mac's bash 3.2 has not, so there the test is skipped, having run nothing, and on Linux never.
if [ "$(uname)" = Darwin ]; then
  echo "check-lanes.test.sh skipped: the lanes run only on Linux, with bash 4 and flock, as a worker is"
  exit 0
fi

here="$(cd "$(dirname "$0")" && pwd)"
repo="$(cd "$here/../.." && pwd)"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
# The threshold and the choice are check-lanes.sh's own, whatever the shell that runs the scripts
# area set.
unset LANES_MIN_MEMORY LANES_AT_ONCE
pass=0 fail=0
check() { # name, condition result[, what came out]
  if [ "$2" = 0 ]; then
    pass=$((pass + 1)); echo "ok   $1"
  else
    fail=$((fail + 1)); echo "FAIL $1"
    [ -z "${3:-}" ] || printf '%s\n' "$3" | sed 's/^/     /'
  fi
}

# --- On a Mac ----------------------------------------------------------------------------------
# This file run again with a fake uname that says Darwin, and a folder of its own for temporary
# files, which a run that started anything would use.
mkdir -p "$tmp/mac/bin" "$tmp/mac/tmp"
printf '#!/bin/sh\necho Darwin\n' > "$tmp/mac/bin/uname" && chmod +x "$tmp/mac/bin/uname"
mac="$(PATH="$tmp/mac/bin:$PATH" TMPDIR="$tmp/mac/tmp" bash "$here/check-lanes.test.sh" 2>&1)"
mac_rc=$?
check "on a Mac the test says it is skipped and passes" \
  $([ "$mac_rc" = 0 ] && [ "$(printf '%s\n' "$mac" | wc -l)" = 1 ] && printf '%s' "$mac" | grep -q 'skipped' \
    && [ -z "$(ls -A "$tmp/mac/tmp")" ]; echo $?) "exit $mac_rc"$'\n'"$mac"

# memory <bytes|max>: a fake cgroup whose limit is that, on a machine with 16 GiB.
memory() {
  rm -rf "$tmp/cg" && mkdir -p "$tmp/cg"
  echo "$1" > "$tmp/cg/memory.max"
  echo "MemTotal:       16777216 kB" > "$tmp/cg/meminfo"
  export LANES_CGROUP="$tmp/cg" LANES_MEMINFO="$tmp/cg/meminfo"
}
GiB=1073741824

# lanes <script>: the script run in a fresh shell with check-lanes.sh sourced, its output in
# $tmp/out and its status in rc.
lanes() {
  bash -c "set -uo pipefail; . '$here/check-lanes.sh'; $1" > "$tmp/out" 2>&1
  rc=$?
}

# --- The memory --------------------------------------------------------------------------------
memory $((6 * GiB))
check "the memory is the worker's own limit" $([ "$(bash -c ". '$here/check-lanes.sh'; lanes_memory")" = $((6 * GiB)) ]; echo $?)
memory max
check "no limit is the machine's memory" $([ "$(bash -c ". '$here/check-lanes.sh'; lanes_memory")" = $((16 * GiB)) ]; echo $?)
rm -rf "$tmp/cg" && mkdir -p "$tmp/cg/memory"
echo 9223372036854771712 > "$tmp/cg/memory/memory.limit_in_bytes"
echo "MemTotal:       3145728 kB" > "$tmp/cg/meminfo"
check "cgroup v1's limit is read, and never more than the machine has" \
  $([ "$(bash -c ". '$here/check-lanes.sh'; lanes_memory")" = $((3 * GiB)) ]; echo $?)

# --- At once, and in turn ----------------------------------------------------------------------
# meet <me> <other>: an area that waits up to 10 seconds for the other to have started.
cat > "$tmp/areas.sh" << 'EOF'
meet() {
  touch "$T/$1"
  for _ in $(seq 1 100); do [ -e "$T/$2" ] && { echo "$1 met $2"; return 0; }; sleep 0.1; done
  echo "$1 never met $2"; return 1
}
# alone <name>: an area that fails when another runs beside it, and logs its start.
alone() {
  echo "$1" >> "$T/order"
  mkdir "$T/busy" 2> /dev/null || { echo "$1 ran beside another"; return 1; }
  sleep 0.3
  rmdir "$T/busy"
}
fails() { echo "$1 ran"; echo "$1" >> "$T/ran"; return 3; }
passes() { echo "$1 ran"; echo "$1" >> "$T/ran"; }
# talk <name> <lines>: prints its lines slowly, so another area's print between them.
talk() { local i; for i in $(seq 1 "$2"); do echo "$1 line $i"; sleep 0.01; done; [ "$1" != loud ]; }
EOF
export T="$tmp/t"
fresh() { rm -rf "$T" && mkdir -p "$T"; }

memory $((12 * GiB))
fresh
lanes ". '$tmp/areas.sh'; lane_area 1 a1 alone a1; lane_area 2 b1 alone b1; lane_area 1 a2 alone a2; lane_area 2 b2 alone b2; lanes_run; echo \"rc=\$?\""
check "the lanes run in turn by default" \
  $(grep -q '^rc=0$' "$tmp/out" && [ "$(tr '\n' ' ' < "$T/order")" = "a1 a2 b1 b2 " ] \
    && grep -q 'run in turn: LANES_AT_ONCE is not 1' "$tmp/out"; echo $?) \
  "$(cat "$tmp/out"; cat "$T/order" 2> /dev/null)"

memory $((12 * GiB))
fresh
lanes "export LANES_AT_ONCE=1; . '$tmp/areas.sh'; lane_area 1 one meet one two; lane_area 2 two meet two one; lanes_run; echo \"rc=\$?\"; printf '%s' \"\$lanes_summary\""
check "the lanes run at once when asked" \
  $([ "$rc" = 0 ] && grep -q '^rc=0$' "$tmp/out" && grep -q '^one met two$' "$tmp/out" && grep -q '^two met one$' "$tmp/out" \
    && grep -q '^ok one (' "$tmp/out" && grep -q '^ok two (' "$tmp/out" && grep -q 'run at once' "$tmp/out"; echo $?) "$(cat "$tmp/out")"

memory $((12 * GiB - 1))
fresh
lanes "export LANES_AT_ONCE=1; . '$tmp/areas.sh'; lane_area 1 a1 alone a1; lane_area 2 b1 alone b1; lane_area 1 a2 alone a2; lane_area 2 b2 alone b2; lanes_run; echo \"rc=\$?\""
check "little memory runs them in turn, even when asked to run at once" \
  $(grep -q '^rc=0$' "$tmp/out" && [ "$(tr '\n' ' ' < "$T/order")" = "a1 a2 b1 b2 " ] \
    && grep -q 'run in turn: [0-9]* MiB of memory, under' "$tmp/out"; echo $?) \
  "$(cat "$tmp/out"; cat "$T/order" 2> /dev/null)"

memory $((8 * GiB))
fresh
lanes ". '$tmp/areas.sh'; lane_area 1 a1 alone a1; lane_area 2 b1 alone b1; lanes_run; echo \"rc=\$?\""
check "a worker of 8 GiB runs them in turn" \
  $(grep -q '^rc=0$' "$tmp/out" && [ "$(tr '\n' ' ' < "$T/order")" = "a1 b1 " ] && grep -q 'run in turn' "$tmp/out"; echo $?) \
  "$(cat "$tmp/out"; cat "$T/order" 2> /dev/null)"

memory $((12 * GiB))
fresh
lanes ". '$tmp/areas.sh'; lane_area 1 bad fails bad; lane_area 1 after passes after; lane_area 2 other passes other; lanes_run; echo \"rc=\$?\"; printf '%s' \"\$lanes_summary\""
check "one failing area fails the check and stops no other" \
  $(grep -q '^rc=1$' "$tmp/out" && [ "$(sort "$T/ran" | tr '\n' ' ')" = "after bad other " ] \
    && grep -q '^FAIL bad (' "$tmp/out" && grep -q '^ok after (' "$tmp/out" && grep -q '^ok other (' "$tmp/out"; echo $?) "$(cat "$tmp/out")"

# --- The output --------------------------------------------------------------------------------
memory $((12 * GiB))
fresh
lanes "export LANES_AT_ONCE=1; . '$tmp/areas.sh'; lane_area 1 loud talk loud 150; lane_area 2 quiet talk quiet 150; lane_area 2 last passes last; lanes_run"
# whole <name> <heading>: the heading, then exactly the area's own lines, one after the other.
whole() {
  awk -v h="$2" -v n="$1" '
    $0 == h { inside = 1; next }
    inside && $0 ~ "^" n " line " { if ($0 != n " line " (++seen)) bad = 1; next }
    inside { inside = 0 }
    END { exit (bad || seen != 150) }
  ' "$tmp/out"
}
line_of() { grep -n -m 1 -x -- "$1" "$tmp/out" | cut -d: -f1; }
ends="$(grep -n '^end ' "$tmp/out" | tail -n 1 | cut -d: -f1)"
check "each area's output is whole" \
  $([ "$rc" = 1 ] && whole loud "=== loud, failed" && whole quiet "=== quiet" \
    && grep -q '^start loud$' "$tmp/out" && grep -q '^end loud: FAIL' "$tmp/out" && grep -q '^end quiet: ok' "$tmp/out" \
    && [ "$(line_of "=== quiet")" -lt "$(line_of "=== loud, failed")" ] && [ "$ends" -lt "$(line_of "=== loud, failed")" ] \
    && [ "$(grep -c '^loud line ' "$tmp/out")" = 150 ]; echo $?) "$(head -n 20 "$tmp/out")"

# --- The pictures ------------------------------------------------------------------------------
# A browser suite of four processes, each writing its pictures, beside an area of the other lane.
cat >> "$tmp/areas.sh" << 'EOF'
suite() {
  local p
  for p in 1 2 3 4; do
    ( sleep "0.$p"; touch "$T/shots/page$p-desktop.png" "$T/shots/page$p-phone.png" ) &
  done
  wait
}
EOF
memory $((12 * GiB))
fresh
mkdir -p "$T/shots" && touch "$T/shots/stale-desktop.png"
lanes "export LANES_AT_ONCE=1; . '$tmp/areas.sh'; lanes_pictures \"\$T/shots\"; lane_area 1 dotnet passes dotnet; lane_area 2 e2e suite; lanes_run"
emptied="$(sed -n '/^e2e_area() {/,/^}/p' "$repo/.devflow/check.sh" | grep -c 'screenshots')"
before="$(grep -n 'lanes_pictures e2e/screenshots' "$repo/.devflow/check.sh" | head -n 1 | cut -d: -f1)"
runs="$(grep -n '^lanes_run' "$repo/.devflow/check.sh" | head -n 1 | cut -d: -f1)"
check "the pictures are emptied once" \
  $([ "$rc" = 0 ] && [ ! -e "$T/shots/stale-desktop.png" ] && [ "$(ls "$T/shots" | wc -l)" = 8 ] \
    && [ "$emptied" = 0 ] && [ -n "$before" ] && [ -n "$runs" ] && [ "$before" -lt "$runs" ]; echo $?) \
  "$(cat "$tmp/out"; ls "$T/shots"; echo "e2e_area empties: $emptied, check.sh empties at $before, runs the lanes at $runs")"

# --- Stopping ----------------------------------------------------------------------------------
# A check with an area in each lane that never ends, one of them in a session of its own, as e2e
# starts the services, ended as the worker ends it.
memory $((12 * GiB))
fresh
mark="$((RANDOM + 40000))"
cat > "$tmp/stopped.sh" << EOF
set -uo pipefail
export LANES_AT_ONCE=1
. '$here/check-lanes.sh'
trap lanes_stop EXIT
trap 'exit 1' INT TERM
hang() { sleep ${mark}1 & setsid sleep ${mark}2 & touch "\$T/\$1"; wait; }
lane_area 1 one hang one
lane_area 2 two hang two
lanes_run
EOF
bash "$tmp/stopped.sh" > "$tmp/out" 2>&1 &
check_pid=$!
for _ in $(seq 1 100); do [ -e "$T/one" ] && [ -e "$T/two" ] && break; sleep 0.1; done
started="$(pgrep -f "sleep ${mark}" | wc -l)"
kill -TERM "$check_pid"
wait "$check_pid"
sleep 0.5
left="$(ps -e -o stat= -o args= | grep -v '^Z' | grep -c "[s]leep ${mark}")"
check "a check that is stopped leaves nothing running" $([ "$started" = 4 ] && [ "$left" = 0 ]; echo $?) \
  "started $started, left $left"$'\n'"$(cat "$tmp/out")"
pkill -f "sleep ${mark}" 2> /dev/null

# --- An area queued first ------------------------------------------------------------------------
# first: an area that takes a while, its start and end marked; after_first <me> <other>: an area
# that fails when the first has not ended, then meets the other.
cat >> "$tmp/areas.sh" << 'EOF'
first() { touch "$T/first.start"; sleep 0.5; touch "$T/first.end"; echo first >> "$T/order"; }
after_first() {
  [ -e "$T/first.end" ] || { echo "$1 started before first ended"; return 1; }
  meet "$@"
}
EOF
memory $((12 * GiB))
fresh
lanes "export LANES_AT_ONCE=1; . '$tmp/areas.sh'; lane_area 0 first first; lane_area 1 one after_first one two; lane_area 2 two after_first two one; lanes_run; echo \"rc=\$?\"; printf '%s' \"\$lanes_summary\""
check "an area queued first ends before any lane starts" \
  $(grep -q '^rc=0$' "$tmp/out" && grep -q '^one met two$' "$tmp/out" && grep -q '^two met one$' "$tmp/out" \
    && grep -q 'run at once' "$tmp/out" && [ "$(grep '^ok ' "$tmp/out" | cut -d' ' -f2 | tr '\n' ' ')" = "first one two " ] \
    && [ "$(grep -n -m 1 "^end first: ok" "$tmp/out" | cut -d: -f1)" -lt "$(grep -n -m 1 '^start one$' "$tmp/out" | cut -d: -f1)" ]; echo $?) "$(cat "$tmp/out")"

memory $((12 * GiB))
fresh
lanes "export LANES_AT_ONCE=1; . '$tmp/areas.sh'; lane_area 0 bad fails bad; lane_area 1 one meet one two; lane_area 2 two meet two one; lanes_run; echo \"rc=\$?\"; printf '%s' \"\$lanes_summary\""
last_heading="$(grep '^=== ' "$tmp/out" | tail -n 1)"
check "an area queued first that fails stops no other" \
  $(grep -q '^rc=1$' "$tmp/out" && grep -q '^one met two$' "$tmp/out" && grep -q '^two met one$' "$tmp/out" \
    && grep -q '^FAIL bad (' "$tmp/out" && grep -q '^ok one (' "$tmp/out" && grep -q '^ok two (' "$tmp/out" \
    && [ "$last_heading" = "=== bad, failed" ] && [ "$(line_of "bad ran")" -gt "$(line_of "=== bad, failed")" ] \
    && [ "$(line_of "bad ran")" -gt "$(grep -n '^end ' "$tmp/out" | tail -n 1 | cut -d: -f1)" ]; echo $?) "$(cat "$tmp/out")"

memory $((12 * GiB - 1))
fresh
lanes ". '$tmp/areas.sh'; lane_area 1 a1 alone a1; lane_area 2 b1 alone b1; lane_area 0 zero alone zero; lane_area 1 a2 alone a2; lanes_run; echo \"rc=\$?\""
check "little memory runs the first area, then the lanes in turn" \
  $(grep -q '^rc=0$' "$tmp/out" && [ "$(tr '\n' ' ' < "$T/order")" = "zero a1 a2 b1 " ] && grep -q 'run in turn' "$tmp/out"; echo $?) \
  "$(cat "$tmp/out"; cat "$T/order" 2> /dev/null)"

memory $((12 * GiB))
fresh
mark="$((RANDOM + 40000))"
cat > "$tmp/stopped-first.sh" << EOF
set -uo pipefail
. '$here/check-lanes.sh'
. '$tmp/areas.sh'
trap lanes_stop EXIT
trap 'exit 1' INT TERM
hang() { sleep ${mark}1 & setsid sleep ${mark}2 & touch "\$T/\$1"; wait; }
lane_area 0 zero hang zero
lane_area 1 one passes one
lane_area 2 two passes two
lanes_run
EOF
bash "$tmp/stopped-first.sh" > "$tmp/out" 2>&1 &
check_pid=$!
for _ in $(seq 1 100); do [ -e "$T/zero" ] && break; sleep 0.1; done
started="$(pgrep -f "sleep ${mark}" | wc -l)"
kill -TERM "$check_pid"
wait "$check_pid"
sleep 0.5
left="$(ps -e -o stat= -o args= | grep -v '^Z' | grep -c "[s]leep ${mark}")"
check "a check stopped during the first area leaves nothing running" \
  $([ "$started" = 2 ] && [ "$left" = 0 ] && [ ! -e "$T/ran" ] && ! grep -q '^start one$\|^start two$' "$tmp/out"; echo $?) \
  "started $started, left $left"$'\n'"$(cat "$tmp/out"; cat "$T/ran" 2> /dev/null)"
pkill -f "sleep ${mark}" 2> /dev/null

# The lines of check.sh that queue the core, run with fake areas: lane 0 when e2e runs, lane 1
# before every other area of it when e2e does not.
queues="$(sed -n '/^core_lane=/,/^done$/p' "$repo/.devflow/check.sh")"
queued() { # <whether e2e runs>: the lane and name of each area queued, in order
  bash -c "area() { case \"\$1\" in core | canary | brain | libs) echo true ;; e2e) echo $1 ;; esac; }
    lane_area() { echo \"\$1 \$2\"; }
    $queues" 2>&1 | tr '\n' ',' | sed 's/,$//'
}
check "the check queues the core first when e2e runs" \
  $([ "$(queued true)" = "0 core,1 canary,1 brain,1 libs" ] && [ "$(queued false)" = "1 core,1 canary,1 brain,1 libs" ]; echo $?) \
  "with e2e: $(queued true)"$'\n'"without: $(queued false)"$'\n'"$queues"

# --- The peak ----------------------------------------------------------------------------------
# swing <bytes...>: an area that sets the fake cgroup's memory.current to each value in turn, each
# held for 1.5 seconds, so a sampler of once a second sees every one; swing_fail fails after.
cat >> "$tmp/areas.sh" << 'EOF'
swing() {
  local v
  for v in "$@"; do
    echo "$v" > "$LANES_CGROUP/memory.current.new" && mv "$LANES_CGROUP/memory.current.new" "$LANES_CGROUP/memory.current"
    sleep 1.5
  done
}
swing_fail() { swing "$@"; return 4; }
# swing_stat <whole:anon:shmem...>: as swing, with memory.stat's anon and shmem set beside the
# whole, the rest of the whole the page cache.
swing_stat() {
  local v whole anon shmem
  for v in "$@"; do
    IFS=: read -r whole anon shmem <<< "$v"
    printf 'anon %s\nfile %s\nkernel 0\nshmem %s\nshmem_thp 7\n' "$anon" "$((whole - anon))" "$shmem" \
      > "$LANES_CGROUP/memory.stat.new" && mv "$LANES_CGROUP/memory.stat.new" "$LANES_CGROUP/memory.stat"
    echo "$whole" > "$LANES_CGROUP/memory.current.new" && mv "$LANES_CGROUP/memory.current.new" "$LANES_CGROUP/memory.current"
    sleep 1.5
  done
}
EOF
memory $((12 * GiB))
fresh
echo $((GiB / 2)) > "$tmp/cg/memory.current"
lanes ". '$tmp/areas.sh'; lane_area 1 one swing $((GiB)) $((3 * GiB + GiB / 2)) $((2 * GiB)) $((GiB / 2)); lanes_run; echo \"rc=\$?\"; printf '%s' \"\$lanes_summary\""
check "peak_is_the_highest_memory_seen_while_an_area_runs" \
  $(grep -q '^rc=0$' "$tmp/out" && grep -q '^ok one ([0-9]*s, peak 3.5 GiB)$' "$tmp/out"; echo $?) "$(cat "$tmp/out")"

memory $((12 * GiB))
fresh
echo $((GiB / 2)) > "$tmp/cg/memory.current"
lanes ". '$tmp/areas.sh'; lane_area 1 high swing $((5 * GiB)) $((GiB)); lane_area 2 low swing $((2 * GiB)) $((GiB + GiB / 2)); lanes_run; echo \"rc=\$?\"; printf '%s' \"\$lanes_summary\""
check "each_area_has_its_own_peak" \
  $(grep -q '^rc=0$' "$tmp/out" && grep -q '^ok high ([0-9]*s, peak 5.0 GiB)$' "$tmp/out" \
    && grep -q '^ok low ([0-9]*s, peak 2.0 GiB)$' "$tmp/out"; echo $?) "$(cat "$tmp/out")"

memory $((12 * GiB))
fresh
echo $((GiB / 2)) > "$tmp/cg/memory.current"
lanes ". '$tmp/areas.sh'; lane_area 1 bad swing_fail $((4 * GiB)) $((GiB)); lane_area 2 good swing $((GiB)); lanes_run; echo \"rc=\$?\"; printf '%s' \"\$lanes_summary\""
check "a_failed_area_still_says_its_peak" \
  $(grep -q '^rc=1$' "$tmp/out" && grep -q '^FAIL bad ([0-9]*s, peak 4.0 GiB)$' "$tmp/out" \
    && grep -q '^ok good ([0-9]*s, peak 1.0 GiB)$' "$tmp/out"; echo $?) "$(cat "$tmp/out")"

rm -rf "$tmp/cg" && mkdir -p "$tmp/cg/memory"
echo $((GiB / 2)) > "$tmp/cg/memory/memory.usage_in_bytes"
echo "MemTotal:       16777216 kB" > "$tmp/cg/meminfo"
fresh
lanes "v1() { sleep 1.5; echo $((2 * GiB + GiB / 4)) > \"\$LANES_CGROUP/memory/memory.usage_in_bytes\"; sleep 1.5; }; lane_area 1 one v1; lanes_run; printf '%s' \"\$lanes_summary\""
check "cgroup v1's usage is sampled for the peak" \
  $([ "$rc" = 0 ] && grep -q '^ok one ([0-9]*s, peak 2.2 GiB)$' "$tmp/out"; echo $?) "$(cat "$tmp/out")"

memory $((12 * GiB))
fresh
echo $((GiB / 2)) > "$tmp/cg/memory.current"
printf 'anon %s\nshmem 0\n' $((GiB / 4)) > "$tmp/cg/memory.stat"
lanes ". '$tmp/areas.sh'; lane_area 1 one swing_stat $((8 * GiB)):$((3 * GiB)):$((GiB / 2)) $((GiB)):$((GiB / 2)):0; lanes_run; echo \"rc=\$?\"; printf '%s' \"\$lanes_summary\""
check "the_peak_leaves_out_the_page_cache" \
  $(grep -q '^rc=0$' "$tmp/out" && grep -q '^ok one ([0-9]*s, peak 3.5 GiB, 8.0 with files)$' "$tmp/out"; echo $?) "$(cat "$tmp/out")"

# The whole at its highest with little of it the processes', and the processes at theirs later.
memory $((12 * GiB))
fresh
echo $((GiB / 2)) > "$tmp/cg/memory.current"
printf 'anon %s\nshmem 0\n' $((GiB / 4)) > "$tmp/cg/memory.stat"
lanes ". '$tmp/areas.sh'; lane_area 1 one swing_stat $((7 * GiB)):$((GiB)):0 $((4 * GiB)):$((2 * GiB)):$((GiB / 5)) $((GiB)):$((GiB / 2)):0; lanes_run; echo \"rc=\$?\"; printf '%s' \"\$lanes_summary\""
check "each_of_the_two_keeps_its_own_highest" \
  $(grep -q '^rc=0$' "$tmp/out" && grep -q '^ok one ([0-9]*s, peak 2.2 GiB, 7.0 with files)$' "$tmp/out" \
    && grep -qx 'peak of the check: 2.2 GiB, 7.0 with files' "$tmp/out"; echo $?) "$(cat "$tmp/out")"

rm -rf "$tmp/cg" && mkdir -p "$tmp/cg/memory"
echo $((GiB / 2)) > "$tmp/cg/memory/memory.usage_in_bytes"
printf 'rss 1\nshmem 1\ntotal_rss %s\ntotal_shmem 0\n' $((GiB / 4)) > "$tmp/cg/memory/memory.stat"
echo "MemTotal:       16777216 kB" > "$tmp/cg/meminfo"
fresh
lanes "v1() { sleep 1.5; printf 'rss 1\nshmem 1\ntotal_rss %s\ntotal_cache %s\ntotal_shmem %s\n' $((GiB + GiB / 2)) $((4 * GiB)) $((GiB / 2)) > \"\$LANES_CGROUP/memory/memory.stat\"; echo $((6 * GiB)) > \"\$LANES_CGROUP/memory/memory.usage_in_bytes\"; sleep 1.5; }; lane_area 1 one v1; lanes_run; printf '%s' \"\$lanes_summary\""
check "cgroup_v1_leaves_it_out_too" \
  $([ "$rc" = 0 ] && grep -q '^ok one ([0-9]*s, peak 2.0 GiB, 6.0 with files)$' "$tmp/out"; echo $?) "$(cat "$tmp/out")"

memory $((12 * GiB))
fresh
echo $((GiB / 2)) > "$tmp/cg/memory.current"
lanes ". '$tmp/areas.sh'; lane_area 1 one swing $((3 * GiB + GiB / 2)) $((GiB)); lanes_run; printf '%s' \"\$lanes_summary\" > '$T/summary'"
check "without_memory_stat_only_the_whole_is_said" \
  $([ "$rc" = 0 ] && grep -qx 'ok one ([0-9]*s, peak 3.5 GiB)' "$T/summary" \
    && [ "$(tail -n 1 "$T/summary")" = "peak of the check: 3.5 GiB" ] && ! grep -q 'with files' "$tmp/out" "$T/summary"; echo $?) \
  "$(cat "$tmp/out" "$T/summary")"

memory $((12 * GiB))
fresh
lanes ". '$tmp/areas.sh'; lane_area 1 one passes one; lane_area 2 bad fails bad; lanes_peak_start \"\$T/setup.peak\"; lanes_peak_stop \"\$T/setup.peak\"; echo \"setup=[\$(lanes_peak_note \"\$T/setup.peak\")]\"; lanes_run; echo \"rc=\$?\"; printf '%s' \"\$lanes_summary\" > '$T/summary'"
check "no_cgroup_means_no_peak" \
  $(grep -q '^rc=1$' "$tmp/out" && grep -q '^setup=\[\]$' "$tmp/out" \
    && grep -qx 'ok one ([0-9]*s)' "$T/summary" && grep -qx 'FAIL bad ([0-9]*s)' "$T/summary" \
    && [ "$(wc -l < "$T/summary")" = 2 ] && ! grep -q 'peak' "$tmp/out"; echo $?) "$(cat "$tmp/out" "$T/summary")"

# The setup measured in the same shell before the lanes, as check.sh does, the highest of all.
memory $((12 * GiB))
fresh
echo $((GiB / 2)) > "$tmp/cg/memory.current"
printf 'anon %s\nshmem 0\n' $((GiB / 4)) > "$tmp/cg/memory.stat"
lanes ". '$tmp/areas.sh'; lane_area 1 one swing_stat $((2 * GiB)):$((GiB)):0; lane_area 2 two swing_stat $((5 * GiB)):$((3 * GiB)):$((GiB / 2)) $((GiB)):$((GiB / 2)):0; lanes_peak_start \"\$T/setup.peak\"; swing_stat $((8 * GiB)):$((2 * GiB)):0 $((GiB)):$((GiB / 2)):0; lanes_peak_stop \"\$T/setup.peak\"; echo \"setup=[\$(lanes_peak_note \"\$T/setup.peak\")]\"; lanes_run; printf '%s' \"\$lanes_summary\" > '$T/summary'"
check "the_check_says_its_whole_peak" \
  $([ "$rc" = 0 ] && grep -q '^setup=\[, peak 2.0 GiB, 8.0 with files\]$' "$tmp/out" \
    && grep -qx 'ok two ([0-9]*s, peak 3.5 GiB, 5.0 with files)' "$T/summary" \
    && [ "$(tail -n 1 "$T/summary")" = "peak of the check: 3.5 GiB, 8.0 with files" ] && [ "$(grep -c '^peak of the check' "$T/summary")" = 1 ]; echo $?) \
  "$(cat "$tmp/out" "$T/summary")"

memory $((12 * GiB))
fresh
echo $((GiB / 2)) > "$tmp/cg/memory.current"
lanes ". '$tmp/areas.sh'; lane_area 1 one swing $((GiB + GiB / 2)); lanes_run; printf '%s' \"\$lanes_summary\" > '$T/summary'"
check "without a setup measured, the check's peak is its areas' highest" \
  $([ "$rc" = 0 ] && [ "$(tail -n 1 "$T/summary")" = "peak of the check: 1.5 GiB" ]; echo $?) "$(cat "$tmp/out" "$T/summary")"

# A sampler ends with its area, and with a check that is stopped: no process of the check, every
# one of which has the mark in its environment, is left.
alive_with() { # <mark>: how many live processes have LANES_TEST_MARK=<mark> in their environment
  local n=0 p
  for p in /proc/[0-9]*; do
    [ "$(sed 's/^.*) \(.\).*/\1/' "$p/stat" 2> /dev/null)" = Z ] && continue
    { tr '\0' '\n' < "$p/environ"; } 2> /dev/null | grep -qx "LANES_TEST_MARK=$1" && n=$((n + 1))
  done
  echo "$n"
}
memory $((12 * GiB))
fresh
echo $((GiB / 2)) > "$tmp/cg/memory.current"
mark="$((RANDOM + 40000))"
LANES_TEST_MARK="$mark" bash -c "set -uo pipefail; . '$here/check-lanes.sh'; . '$tmp/areas.sh'; lane_area 1 one passes one; lane_area 2 bad fails bad; lanes_peak_start \"\$T/setup.peak\"; sleep 1.2; lanes_peak_stop \"\$T/setup.peak\"; lanes_run" > "$tmp/out" 2>&1
sleep 0.3
check "a sampler ends with its area, failed or not" $([ "$(alive_with "$mark")" = 0 ]; echo $?) \
  "left $(alive_with "$mark")"$'\n'"$(cat "$tmp/out")"

# Stopped while the setup runs, outside the lanes, and while an area runs. The setup's own sleep is
# the test's to end, as check.sh's finish ends the setup's processes; the sampler is lanes_stop's.
mark="$((RANDOM + 40000))"
cat > "$tmp/stopped-peak.sh" << EOF
set -uo pipefail
. '$here/check-lanes.sh'
trap lanes_stop EXIT
trap 'exit 1' INT TERM
hang() { touch "\$T/\$1"; sleep ${mark}1 & wait; }
lane_area 1 one hang one
if [ "\$1" = setup ]; then lanes_peak_start "\$T/setup.peak"; touch "\$T/setup"; sleep ${mark}3 & wait; fi
lanes_run
EOF
for when in setup area; do
  fresh
  LANES_TEST_MARK="$mark" bash "$tmp/stopped-peak.sh" "$when" > "$tmp/out" 2>&1 &
  check_pid=$!
  for _ in $(seq 1 100); do { [ -e "$T/one" ] || [ -e "$T/setup" ]; } && break; sleep 0.1; done
  sleep 1.2
  kill -TERM "$check_pid"
  wait "$check_pid"
  pkill -f "sleep ${mark}3" 2> /dev/null
  # Sooner than a sampler's second, after which it would end by itself, its shell gone.
  sleep 0.2
  check "a check stopped during the $when leaves no sampler running" $([ "$(alive_with "$mark")" = 0 ]; echo $?) \
    "left $(alive_with "$mark")"$'\n'"$(cat "$tmp/out")"
  pkill -f "sleep ${mark}" 2> /dev/null
done

echo "$pass passed, $fail failed"
[ "$fail" = 0 ]
