# The lanes of .devflow/check.sh, sourced by it: its areas in two lanes that run one after the other,
# or at once when LANES_AT_ONCE=1 asks for it and the worker has the memory for both, after those it
# queues to run alone first, each area's output kept whole.
# Tested with fake areas by check-lanes.test.sh, which the scripts area runs.
#
#   lane_area <lane> <name> <command...>   queues an area in lane 0, 1 or 2, its command's status
#                                          its result; the command runs in the shell of its lane, so
#                                          an area sees what an earlier one of its lane set; lane 0
#                                          runs whole, alone, before lanes 1 and 2 start
#   lanes_run                              runs the queued areas, and returns 1 when one failed;
#                                          lanes_turn=1 before it runs them in turn whatever
#                                          LANES_AT_ONCE and the memory say
#   lanes_stop                             ends every process the lanes started, for a trap
#   lanes_memory                           the bytes of memory this machine may use
#   lanes_at_once                          whether LANES_AT_ONCE=1 asks for the lanes at once and the
#                                          memory is enough for it
#   lanes_pictures <folder>                empties the folder of pictures, once, before they part
#   lanes_peak_start <file>                samples the memory the worker uses into the file, once a
#                                          second, for a step run outside the lanes, as the setup
#   lanes_peak_stop <file>                 ends the file's sampler, leaving its highest in the file
#   lanes_peak_note <file>                 ", peak <n> GiB, <m> with files" of the file for a summary
#                                          line, ", peak <m> GiB" without memory.stat, or nothing
#
# While the lanes run, a line is printed as each area starts and ends, and an area's own output,
# stdout and stderr, under its heading "=== <name>" when it passes, or after both lanes ended when
# it fails, so the failures come last, where the kept tail of the output has them. Then lanes_run
# sets lanes_summary, "ok <name> (<seconds>s, peak <n> GiB, <m> with files)" or "FAIL <name>
# (<seconds>s, peak <n> GiB, <m> with files)" for each area in the order queued, then "peak of the
# check: <n> GiB, <m> with files", the highest of them and of any step measured before in the same
# shell, as the check's setup; the peaks are left out where the worker has no cgroup file, so on a
# laptop the lines are as they were. Lane 0 runs first, whether lanes 1 and 2 then run at once or
# in turn, and its failure stops neither: every area still runs. In turn, lane 1 runs whole, then
# lane 2. An area runs with stdin from /dev/null.
#
# The peak is two numbers, each the highest the worker's cgroup used while the area ran, under
# LANES_CGROUP, read when the area starts, once a second while it runs and when it ends, in GiB with
# one decimal. The first, <n>, is what its processes needed: anon and shmem in memory.stat (v2), or
# total_rss and total_shmem in memory/memory.stat (v1). shmem counts since Postgres' shared buffers
# are there and cannot be given back; file already holds shmem, so it is not added from there. The
# second, <m> "with files", is the whole, memory.current (v2) or memory/memory.usage_in_bytes (v1),
# which counts the page cache too, the files the kernel keeps in memory and gives back when
# something else needs the room, as the limit does: it shows whether the limit was reached, while
# the first says what the work needed, from which the memory per worker can be chosen. Each keeps
# its own highest, so the two need not have been seen at once. Without memory.stat only the whole
# is said, "peak <m> GiB", as before. Neither is the area's own processes alone: the agent's memory
# and whatever else the worker holds, Postgres among it, count too. In turn that is close to the
# area's own; with the lanes at once it is both lanes together, so two areas side by side show each
# other's memory. A spike shorter than a second can be missed.
# It is not memory.peak, which counts from the container's start and cannot be reset for each area
# on every kernel the workers run. The sampler ends with its area, failed or not, and lanes_stop
# ends it with the lanes; it ends by itself, too, within a second of the shell that started it.
#
# The lanes run in turn unless LANES_AT_ONCE is 1, since a check must fail only when the work is
# wrong. At once, on workers of 6 GiB and 8 processors at a load up to 33, the checks of #726 and
# #750, on 2026-12-27 and 2026-12-28, failed twice each on tests the cards did not touch, Postgres
# connections and page loads timing out and the browser crashing, so Dev flow stopped both, and
# the same check in turn passed. Each such stop costs about an hour and holds back every card
# after it; in turn a check takes about 3 minutes longer, 923 s against 754 s as measured on
# 2026-12-14. LANES_AT_ONCE=1 is for a machine strong enough to run them side by side.
#
# With LANES_AT_ONCE=1 the memory is the second condition. It is the worker's own limit, its
# cgroup's memory.max (v2) or memory.limit_in_bytes (v1), under LANES_CGROUP, /sys/fs/cgroup by
# default, or the machine's memory in LANES_MEMINFO, /proc/meminfo, when there is no limit,
# whichever is less. At least LANES_MIN_MEMORY bytes, 12 GiB by default, runs the lanes at once; a
# worker with Dev flow's default of 2 GB runs them in turn. Measured on 2026-12-14, on a worker of
# 8 processors: Dev flow's C# tests hold about 2 GiB and the browser tests with the platform about
# 3.2 GiB, so the two side by side need more than 4 GiB. At once they peaked at a limit of 6 GiB
# with up to 800 MiB swapped; on 2026-12-28, on a worker of 6 GiB with no swap, the kernel killed
# 59 processes at that limit, browsers among them, and the browser tests and Dev flow's failed. On
# 2026-12-30, on a worker of 8 GiB with no swap, the kernel killed 7 processes, browsers among
# them, and five browser tests failed. Hence 12 GiB, and a worker of 6 or 8 GiB runs them in turn
# even with LANES_AT_ONCE=1.
#
# Needs bash, flock and ps, from util-linux and procps; Linux only, as the check is.

LANES_CGROUP="${LANES_CGROUP:-/sys/fs/cgroup}"
LANES_MEMINFO="${LANES_MEMINFO:-/proc/meminfo}"
LANES_MIN_MEMORY="${LANES_MIN_MEMORY:-12884901888}"
LANES_AT_ONCE="${LANES_AT_ONCE:-0}"

lanes_queue=() lanes_of=() lanes_names=() lanes_pids=() lanes_summary="" lanes_dir="" lanes_turn=0
lanes_peak="" lanes_peak_procs="" lanes_samplers="${TMPDIR:-/tmp}/check-lanes-samplers.$$"

lane_area() {
  local lane="$1" name="$2"
  shift 2
  lanes_of+=("$lane")
  lanes_names+=("$name")
  lanes_queue+=("$(printf '%q ' "$@")")
}

lanes_memory() {
  local limit="" total v
  for v in "$LANES_CGROUP/memory.max" "$LANES_CGROUP/memory/memory.limit_in_bytes"; do
    [ -r "$v" ] || continue
    limit="$(tr -d '[:space:]' < "$v")"
    break
  done
  case "$limit" in '' | max | *[!0-9]*) limit="" ;; esac
  total="$(awk '$1 == "MemTotal:" { printf "%.0f", $2 * 1024 }' "$LANES_MEMINFO" 2> /dev/null)"
  case "$total" in '' | *[!0-9]*) total="" ;; esac
  if [ -z "$limit" ] || { [ -n "$total" ] && [ "$limit" -gt "$total" ]; }; then limit="$total"; fi
  echo "${limit:-0}"
}

lanes_at_once() { [ "$LANES_AT_ONCE" = 1 ] && [ "$(lanes_memory)" -ge "$LANES_MIN_MEMORY" ]; }

lanes_pictures() {
  mkdir -p "$1" && rm -f "$1"/*.png
}

# lanes_say <file>: the file's lines, printed whole, never inside another lane's.
lanes_say() { flock "$lanes_dir/lock" cat "$1"; }
lanes_line() { printf '%s\n' "$1" > "$lanes_dir/line.$BASHPID"; lanes_say "$lanes_dir/line.$BASHPID"; }

# lane_go <lane>: every area of the lane in order, each's status, time and output in lanes_dir.
lane_go() {
  local i start end rc
  for i in "${!lanes_queue[@]}"; do
    [ "${lanes_of[$i]}" = "$1" ] || continue
    lanes_line "start ${lanes_names[$i]}"
    start="$(date +%s)"
    lanes_peak_start "$lanes_dir/$i.peak"
    eval "${lanes_queue[$i]}" > "$lanes_dir/$i.out" 2>&1 < /dev/null
    rc=$?
    end="$(date +%s)"
    lanes_peak_stop "$lanes_dir/$i.peak"
    echo "$(( end - start ))" > "$lanes_dir/$i.time"
    echo "$rc" > "$lanes_dir/$i.rc"
    if [ "$rc" = 0 ]; then
      lanes_line "end ${lanes_names[$i]}: ok ($(cat "$lanes_dir/$i.time")s)"
      { echo; echo "=== ${lanes_names[$i]}"; cat "$lanes_dir/$i.out"; } > "$lanes_dir/$i.whole"
      lanes_say "$lanes_dir/$i.whole"
    else
      lanes_line "end ${lanes_names[$i]}: FAIL, exit $rc ($(cat "$lanes_dir/$i.time")s), its output comes last"
    fi
  done
}

lanes_run() {
  local i lane status=0 time peak
  lanes_dir="$(mktemp -d "${TMPDIR:-/tmp}/check-lanes.XXXXXX")" || return 1
  : > "$lanes_dir/lock"
  # Lane 0 alone first, in the background with its pid in lanes_pids, so that lanes_stop ends it
  # and a check stopped meanwhile leaves by its trap before either lane starts.
  if [[ " ${lanes_of[*]-} " == *" 0 "* ]]; then
    echo "=== lane 0 runs alone, before the lanes"
    lane_go 0 &
    lanes_pids=("$!")
    wait "$!"
    lanes_pids=()
  fi
  if [ "$lanes_turn" != 1 ] && lanes_at_once; then
    echo "=== the lanes run at once: LANES_AT_ONCE is 1, and $(( $(lanes_memory) / 1048576 )) MiB of memory, at least $(( LANES_MIN_MEMORY / 1048576 )) runs them at once"
    for lane in 1 2; do
      lane_go "$lane" &
      lanes_pids+=("$!")
    done
    wait "${lanes_pids[@]}"
  else
    if [ "$lanes_turn" = 1 ]; then
      echo "=== the lanes run in turn, as lanes_turn says"
    elif [ "$LANES_AT_ONCE" != 1 ]; then
      echo "=== the lanes run in turn: LANES_AT_ONCE is not 1, since at once a busy worker failed areas that pass in turn"
    else
      echo "=== the lanes run in turn: $(( $(lanes_memory) / 1048576 )) MiB of memory, under the $(( LANES_MIN_MEMORY / 1048576 )) that runs them at once"
    fi
    for lane in 1 2; do
      lane_go "$lane" &
      lanes_pids=("$!")
      wait "$!"
    done
  fi
  lanes_pids=()
  lanes_summary=""
  for i in "${!lanes_queue[@]}"; do
    time="$(cat "$lanes_dir/$i.time" 2> /dev/null || echo 0)"
    peak="$(lanes_peak_note "$lanes_dir/$i.peak")"
    lanes_peak_raise "$lanes_dir/$i.peak"
    if [ "$(cat "$lanes_dir/$i.rc" 2> /dev/null)" = 0 ]; then
      lanes_summary="${lanes_summary}ok ${lanes_names[$i]} (${time}s$peak)"$'\n'
    else
      lanes_summary="${lanes_summary}FAIL ${lanes_names[$i]} (${time}s$peak)"$'\n'
      status=1
      echo
      echo "=== ${lanes_names[$i]}, failed"
      cat "$lanes_dir/$i.out" 2> /dev/null
    fi
  done
  # The check's peak, the highest of every area's and of what was measured before in this shell, as
  # the setup, last.
  [ -z "$lanes_peak" ] || lanes_summary="${lanes_summary}peak of the check: $(lanes_peak_say "$lanes_peak" "$lanes_peak_procs")"$'\n'
  rm -rf "$lanes_dir"
  rmdir "$lanes_samplers" 2> /dev/null
  return "$status"
}

# --- The peak ----------------------------------------------------------------------------------
# lanes_used: "<whole> [<processes>]", the bytes the worker's cgroup uses now, memory.current (v2)
# or memory/memory.usage_in_bytes (v1) under LANES_CGROUP, then those its processes use, anon and
# shmem in memory.stat (v2) or total_rss and total_shmem in memory/memory.stat (v1), the page cache
# left out, when that file says them; fails when there is no whole.
lanes_used() {
  local f v stat anon shmem procs
  for f in "$LANES_CGROUP/memory.current" "$LANES_CGROUP/memory/memory.usage_in_bytes"; do
    [ -r "$f" ] || continue
    read -r v < "$f" 2> /dev/null || continue
    case "$v" in '' | *[!0-9]*) continue ;; esac
    if [ "${f##*/}" = memory.current ]; then
      stat="$LANES_CGROUP/memory.stat" anon=anon shmem=shmem
    else
      stat="$LANES_CGROUP/memory/memory.stat" anon=total_rss shmem=total_shmem
    fi
    procs="$(awk -v a="$anon" -v s="$shmem" '
      $1 == a && $2 ~ /^[0-9]+$/ { n = $2; seen = 1 } $1 == s && $2 ~ /^[0-9]+$/ { m = $2 }
      END { if (seen) printf "%.0f", n + m }' "$stat" 2> /dev/null)"
    echo "$v${procs:+ $procs}"
    return 0
  done
  return 1
}

# lanes_peak_keep <file>: the file holds "<whole> [<processes>]", each the higher of what it held
# and what is used now, so the two highest need not be seen at once.
lanes_peak_keep() {
  local now procs old=0 oldp="" new newp
  read -r now procs <<< "$(lanes_used)" && [ -n "$now" ] || return 0
  [ -r "$1" ] && read -r old oldp < "$1"
  new="$now" newp="$oldp"
  [ "${old:-0}" -gt "$new" ] && new="$old"
  if [ -n "$procs" ] && { [ -z "$oldp" ] || [ "$procs" -gt "$oldp" ]; }; then newp="$procs"; fi
  [ "$new" != "${old:-0}" ] || [ "$newp" != "$oldp" ] || return 0
  echo "$new${newp:+ $newp}" > "$1.new" && mv -f "$1.new" "$1"
}

# lanes_peak_start <file>: samples the memory used into the file once a second until
# lanes_peak_stop, starting with a sample now; nothing without a cgroup file. The sampler is no
# child of the shell that starts it, so an area's own `wait` never waits for it; its pid is kept in
# lanes_samplers, where lanes_stop ends it, and it ends itself when that shell is gone.
lanes_peak_start() {
  local owner="$BASHPID"
  rm -f "$1" "$1.new" "$1.pid"
  lanes_used > /dev/null || return 0
  lanes_peak_keep "$1"
  mkdir -p "$lanes_samplers"
  (
    (
      trap - EXIT INT TERM
      while kill -0 "$owner" 2> /dev/null; do sleep 1; lanes_peak_keep "$1"; done
    ) < /dev/null > /dev/null 2>&1 &
    echo "$!" > "$1.pid"
    echo "$!" > "$lanes_samplers/$!"
  )
}

# lanes_peak_end <pid>: the sampler and its sleep ended.
lanes_peak_end() {
  local all
  all="$(lanes_tree "$1")"
  # shellcheck disable=SC2086
  kill -TERM $all 2> /dev/null
  rm -f "$lanes_samplers/$1"
}

# lanes_peak_stop <file>: ends the file's sampler, takes a last sample, and raises lanes_peak, the
# check's peak, to the file's.
lanes_peak_stop() {
  local pid="" _
  [ -r "$1.pid" ] && read -r pid < "$1.pid"
  if [ -n "$pid" ]; then
    lanes_peak_end "$pid"
    for _ in $(seq 1 20); do lanes_alive "$pid" || break; sleep 0.05; done
    lanes_peak_keep "$1"
  fi
  rm -f "$1.pid" "$1.new"
  lanes_peak_raise "$1"
}

# lanes_peak_raise <file>: lanes_peak and lanes_peak_procs, the highest whole and processes'
# memory measured in this shell, each raised to the file's.
lanes_peak_raise() {
  local peak procs
  [ -r "$1" ] && read -r peak procs < "$1" && [ -n "$peak" ] || return 0
  if [ -z "$lanes_peak" ] || [ "$peak" -gt "$lanes_peak" ]; then lanes_peak="$peak"; fi
  if [ -n "$procs" ] && { [ -z "$lanes_peak_procs" ] || [ "$procs" -gt "$lanes_peak_procs" ]; }; then
    lanes_peak_procs="$procs"
  fi
}

# lanes_gib <bytes>: in GiB with one decimal.
lanes_gib() { awk -v b="$1" 'BEGIN { printf "%.1f GiB", b / 1073741824 }'; }

# lanes_peak_say <whole> [<processes>]: "<processes> GiB, <whole> with files", or "<whole> GiB"
# without the processes'.
lanes_peak_say() {
  if [ -n "${2:-}" ]; then
    awk -v p="$2" -v w="$1" 'BEGIN { printf "%.1f GiB, %.1f with files", p / 1073741824, w / 1073741824 }'
  else
    lanes_gib "$1"
  fi
}

# lanes_peak_note <file>: ", peak <GiB>[, <GiB> with files]" for a summary line, or nothing when no
# peak was measured.
lanes_peak_note() {
  local peak procs
  [ -r "$1" ] && read -r peak procs < "$1" && [ -n "$peak" ] || return 0
  printf ', peak %s' "$(lanes_peak_say "$peak" "$procs")"
}

# lanes_tree <pid>: the pid and every process under it, parents first.
lanes_tree() {
  ps -e -o pid= -o ppid= | awk -v top="$1" '
    { parent[$1] = $2; pids[++n] = $1 }
    END {
      keep[top] = 1; print top
      do { more = 0; for (i = 1; i <= n; i++) { p = pids[i]; if (!(p in keep) && (parent[p] in keep)) { keep[p] = 1; print p; more = 1 } } } while (more)
    }'
}

# lanes_alive <pid...>: whether any of them still runs, a zombie not counted.
lanes_alive() {
  ps -o stat= -p "$(IFS=,; echo "$*")" 2> /dev/null | grep -v '^Z' > /dev/null
}

# Every process under the lanes is stopped first, then the tree is read again, so none can start
# another between reading the tree and ending it; then all are ended, and killed after 5 seconds.
lanes_stop() {
  local pid all=() _
  # The samplers first, which start nothing but a sleep, and are no child of a lane.
  for pid in "$lanes_samplers"/*; do
    [ -e "$pid" ] && lanes_peak_end "${pid##*/}"
  done
  rm -rf "$lanes_samplers"
  for _ in 1 2; do
    for pid in "${lanes_pids[@]+"${lanes_pids[@]}"}"; do
      # shellcheck disable=SC2207
      all+=($(lanes_tree "$pid"))
    done
    [ "${#all[@]}" -gt 0 ] || return 0
    kill -STOP "${all[@]}" 2> /dev/null
  done
  lanes_pids=()
  kill -TERM "${all[@]}" 2> /dev/null
  kill -CONT "${all[@]}" 2> /dev/null
  for _ in $(seq 1 20); do
    lanes_alive "${all[@]}" || return 0
    sleep 0.25
  done
  kill -KILL "${all[@]}" 2> /dev/null
  return 0
}
