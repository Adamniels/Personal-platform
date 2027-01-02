#!/usr/bin/env bash
# The release program: runs scripts/deploy/release.sh when the platform asks for a release through
# a shared folder, writes its progress there, and says on every start what can be released. It
# runs on the Mac mini that holds the hosted copy, outside Docker, as the owner's user, started by
# the LaunchAgent platform.release when the folder's `request` changes and every 60 seconds, see
# "Releasing from a page" in infra/hosted/README.md, and install-release-agent.sh, which installs
# it.
#
#   bash scripts/deploy/release-agent.sh
#
# The folder is PLATFORM_RELEASES_DIR, ~/platform-releases unless set, and the clone the hosted
# copy is released from PLATFORM_CLONE, ~/platform unless set. Every start:
#
#   1. takes the lock, `running.lock` made by mkdir in the folder, naming this process in `pid` and
#      its start time, as `ps -o lstart=` prints it, in `started`. A lock whose process still runs,
#      its pid alive and started at the time `started` records, is left alone, and the start
#      changes nothing; a lock from before `started` was recorded is judged by its pid alone. One
#      whose process is gone, or whose pid now names another process, as after a restart, is
#      taken over, and a `status` still saying `running` then, or with no lock, says `failed`, since
#      the program stopped during that release;
#   2. records a release made over SSH: the commit infra/hosted/.release names, when it is not the
#      newest `released` line in `history`, gains a `released` line there;
#   3. fetches origin main in the clone, checking nothing out, and writes `available`; a failed
#      fetch keeps the `available` there was, and says why in this program's log;
#   4. reads `request`, when there is one, and removes it. It is taken only when it is exactly
#      `release <40 lowercase hex>` and the commit is `main` or `previous` in `available`; else
#      `status` says `failed` with why, and nothing runs;
#   5. runs the release taken: it copies itself and release.sh to a folder of mktemp -d, since
#      release.sh checks another commit out in the clone, and the copy runs release.sh <commit>
#      from the clone's root, with RELEASE_ROOT the clone, its output to `log`, `status` updated
#      at each `==>` and `release:` line, and a line in `history` when it ends;
#   6. once the lock is let go, tells the owner how the release ended, through the notification
#      service, with the key NOTIFICATIONS_KEY_RELEASE in the clone's infra/hosted/.env, see
#      "Telling the owner" below.
#
# Every file written in the folder is written to a temporary file there and renamed into place,
# so the core never reads half a file. The files and their lines are in "Releasing from a page".
# This program's own output, a time and a line, is its log, ~/Library/Logs/platform-release.log
# under the LaunchAgent.
#
# Written for bash 3.2, the one macOS ships.
set -uo pipefail

dir="${PLATFORM_RELEASES_DIR:-$HOME/platform-releases}"
clone="${PLATFORM_CLONE:-$HOME/platform}"
lock="$dir/running.lock"
stopped_message="the release program stopped during the release; read ~/Library/Logs/platform-release.log and 'Releasing' in infra/hosted/README.md"

now() { date -u +%Y-%m-%dT%H:%M:%SZ; }
say() { printf '%s release-agent: %s\n' "$(now)" "$*"; }

# put <name>: standard input becomes the folder's <name>, through a temporary file in the folder
# renamed over it.
put() {
  local tmp_file
  tmp_file="$(mktemp "$dir/.tmp.$1.XXXXXX")" || {
    say "could not write $dir/$1"
    return 1
  }
  cat > "$tmp_file" && chmod 644 "$tmp_file" && mv -f "$tmp_file" "$dir/$1" && return 0
  rm -f "$tmp_file"
  say "could not write $dir/$1"
  return 1
}

# field <file> <key>: the value of the file's first line for the key, empty when none.
field() {
  [ -f "$dir/$1" ] || return 0
  sed -n "s/^$2 //p; s/^$2\$//p" "$dir/$1" | head -n 1
}

# write_status <state> <commit> <step> <started> <ended> <exit> <message>: every key on its own
# line, one whose value is empty as the key alone.
write_status() {
  local key value i=0
  {
    for key in state commit step started ended exit message; do
      i=$((i + 1))
      eval "value=\${$i}"
      if [ -n "$value" ]; then printf '%s %s\n' "$key" "$value"; else printf '%s\n' "$key"; fi
    done
  } | put status
}

# add_history <commit> <state>: `<time> <commit> <state>` at the end of `history`.
add_history() {
  {
    [ -f "$dir/history" ] && cat "$dir/history"
    printf '%s %s %s\n' "$(now)" "$1" "$2"
  } | put history
}

# running_commit: the commit infra/hosted/.release names, empty when it names none.
running_commit() {
  local c=""
  [ -f "$clone/infra/hosted/.release" ] && c="$(head -n 1 "$clone/infra/hosted/.release")"
  [[ "$c" =~ ^[0-9a-f]{40}$ ]] && printf '%s' "$c"
}

# newest_released [<except>]: the commit of the newest `released` line in history, skipping those
# of <except>.
newest_released() {
  [ -f "$dir/history" ] || return 0
  awk -v except="${1:-}" '$3 == "released" && $2 != except { c = $2 } END { if (c != "") print c }' "$dir/history"
}

# --- Telling the owner. ---------------------------------------------------------------------------
#
# How a release asked for on the page ended goes to the notification service, as the source
# `release` with its own key, see "How a feature sends a notification" in notifications/README.md.
# Only a release this program ran is told: one made over SSH with release.sh is watched by whoever
# runs it, and a refused request is answered on the page. Nothing here changes how the release
# ended: `status`, `history` and the exit are settled before it, and it returns 0 whatever the
# service answers.

TELL_TRIES=6
TELL_PAUSE_SECONDS=10

# clone_env <name>: the value the clone's infra/hosted/.env gives, its last line for the name,
# without surrounding quotes, read without sourcing the file. Only ever read into a variable,
# never printed.
clone_env() {
  local value
  value="$(grep -E "^$1=" "$clone/infra/hosted/.env" 2> /dev/null | tail -n 1)"
  value="${value#*=}"
  case "$value" in
    \"*\") value="${value#\"}" value="${value%\"}" ;;
    \'*\') value="${value#\'}" value="${value%\'}" ;;
  esac
  printf '%s' "$value"
}

# ask_service <method> <route> <json>: one request, its HTTP code printed, 000 or empty when
# nothing answered. The key reaches curl as a config on standard input, written by printf, a bash
# builtin, so it is never in an argument list; the JSON holds no key.
ask_service() {
  printf 'header = "Authorization: Bearer %s"\n' "$release_key" |
    curl --silent --output /dev/null --write-out '%{http_code}' --max-time 5 --config - \
      --header 'Content-Type: application/json' --request "$1" --data "$3" "$service$2" 2> /dev/null
}

# tell_ended <state> <commit> <started>: the source's group, then how the release ended, at most
# TELL_TRIES tries TELL_PAUSE_SECONDS apart, since nothing answers while the platform restarts. A
# refusal, a 4xx, is not tried again. The id, <commit>-<started>, is the same every try, so a try
# whose answer was lost is still one notification. Each text is fixed but for the commit's hex, so
# nothing in the JSON needs escaping.
tell_ended() {
  local state="$1" commit="$2" started="$3" short bind host title body groups json what code try=1
  release_key="$(clone_env NOTIFICATIONS_KEY_RELEASE)"
  if [ -z "$release_key" ]; then
    say "NOTIFICATIONS_KEY_RELEASE is not set in $clone/infra/hosted/.env, so no notification is sent"
    return 0
  fi
  if ! [[ "$release_key" =~ ^ntf_[0-9a-f]{48}$ ]]; then
    release_key=""
    say "NOTIFICATIONS_KEY_RELEASE in $clone/infra/hosted/.env is not ntf_ and 48 hex characters, so no notification is sent"
    return 0
  fi
  # The proxy's published address, as release.sh's health check reaches it; one published on every
  # interface, or by its port alone, is reached on the loopback.
  bind="$(clone_env HOSTED_HTTP_BIND)"
  bind="${bind:-127.0.0.1:9080}"
  host=""
  case "$bind" in *:*) host="${bind%:*}" ;; esac
  case "$host" in "" | 0.0.0.0 | "[::]") host=127.0.0.1 ;; esac
  service="http://$host:${bind##*:}/notifications/api/source"

  short="${commit:0:12}"
  case "$state" in
    released) title="Released" body="$short is running." ;;
    rolled_back) title="Release rolled back" body="$short did not answer, so the previous release runs again. The release page says why." ;;
    *) title="Release failed" body="$short was not released. The release page says why." ;;
  esac
  groups='{"name": "Platform", "groups": [{"key": "release", "name": "Releases", "description": "When a release you asked for has ended", "on_by_default": true}]}'
  json="$(printf '{"id": "%s-%s", "group": "release", "to": "everyone", "title": "%s", "body": "%s", "path": "/settings/release"}' \
    "$commit" "$started" "$title" "$body")"

  while :; do
    # The groups right before the notification, since this program does not run all the time.
    what="the group"
    code="$(ask_service PUT /groups "$groups")"
    if [[ "$code" == 2* ]]; then
      what="the notification"
      code="$(ask_service POST /notifications "$json")"
    fi
    if [ "$what" = "the notification" ] && [[ "$code" == 2* ]]; then
      say "told the owner: $title, $short"
      break
    elif [[ "$code" == 4* ]]; then
      say "the notification service refused $what with $code, so the owner is not told how the release ended; the page shows it"
      break
    elif [ "$try" -ge "$TELL_TRIES" ]; then
      say "the notification service did not take $what after $try tries, the last answered ${code:-nothing}, so the owner is not told how the release ended; the page shows it"
      break
    fi
    try=$((try + 1))
    sleep "$TELL_PAUSE_SECONDS"
  done
  release_key=""
  return 0
}

# --- The run, in the copy. ------------------------------------------------------------------------
#
# bash release-agent.sh --run <commit>, from the copy in its mktemp -d folder, with the lock held
# by this same process, since the start execs it. Never run by hand.

# commit, work, started, step and state are global, since finish, on EXIT, reads them after
# run_release has returned.
run_release() {
  local code message="" rolled_back=0 line out
  commit="$1" work="$2" step=""
  out="$work/log"
  : > "$out"
  started="$(now)"
  # Whatever ends this process, the lock goes, and a status still running says it stopped.
  state=running
  lock_held=1
  finish() {
    if [ "$state" = running ]; then
      write_status failed "$commit" "$step" "$started" "$(now)" "" "$stopped_message"
      add_history "$commit" failed
    fi
    [ -n "$lock_held" ] && rm -rf "$lock"
    rm -rf "$work"
  }
  trap finish EXIT
  trap 'exit 143' TERM
  trap 'exit 130' INT

  write_status running "$commit" "" "$started" "" "" ""
  put log < /dev/null
  say "releasing $commit: bash release.sh $commit, from a copy in $work, in $clone"

  # The output, line by line: each kept in the log, which the folder's `log` is renamed from at
  # each step and message, and each `==>` and `release:` line in `status`.
  { (cd "$clone" && RELEASE_ROOT="$clone" bash "$work/release.sh" "$commit" < /dev/null 2>&1); echo "exit $?"; } |
    while IFS= read -r line; do
      case "$line" in
        "exit "[0-9]*) printf '%s\n' "${line#exit }" > "$work/exit" ;;
        "==> "*)
          printf '%s\n' "$line" >> "$out"
          step="${line#==> }"
          put log < "$out"
          write_status running "$commit" "$step" "$started" "" "" "$message"
          ;;
        "release: "*)
          printf '%s\n' "$line" >> "$out"
          message="${line#release: }"
          case "$message" in "rolled back: "*) : > "$work/rolled-back" ;; esac
          put log < "$out"
          write_status running "$commit" "$step" "$started" "" "" "$message"
          ;;
        *) printf '%s\n' "$line" >> "$out" ;;
      esac
    done
  code="$(cat "$work/exit" 2> /dev/null)"
  code="${code:-1}"
  step="$(sed -n 's/^==> //p' "$out" | tail -n 1)"
  message="$(sed -n 's/^release: //p' "$out" | tail -n 1)"
  [ -e "$work/rolled-back" ] && rolled_back=1

  if [ "$code" = 0 ] && [ "$(running_commit)" = "$commit" ]; then
    state=released
  elif [ "$code" = 0 ]; then
    state=failed
    message="release.sh ended with 0, but infra/hosted/.release does not name $commit"
  elif [ "$rolled_back" -eq 1 ]; then
    state=rolled_back
  else
    state=failed
  fi
  put log < "$out"
  write_status "$state" "$commit" "$step" "$started" "$(now)" "$code" "$message"
  add_history "$commit" "$state"
  say "release of $commit ended: $state, release.sh exited $code${message:+; $message}"
  # What can be released changed with what runs.
  cd "$clone" && write_available
  code=$?
  # The lock goes before the owner is told, so a slow or failed send never holds back the next
  # release. From here on the lock may be another start's, and finish leaves it alone.
  rm -rf "$lock"
  lock_held=""
  tell_ended "$state" "$commit" "$started"
  return "$code"
}

# --- A start. -------------------------------------------------------------------------------------

# started_of <pid>: the start time of process <pid>, as `ps -o lstart=` prints it; empty when none.
started_of() { ps -o lstart= -p "$1" 2> /dev/null; }

# hold_lock: writes this process into the lock just made, `started` before `pid`, so a lock that
# names a process of this program also says when that process started.
hold_lock() {
  started_of "$$" > "$lock/started"
  echo "$$" > "$lock/pid"
}

# take_lock: holds the lock for this process, or returns 1 when another process holds it. A lock
# is held while its pid is alive and started at the time `started` records; a lock from before
# `started` was recorded is held while its pid is alive.
take_lock() {
  local pid started why="which is gone"
  mkdir "$lock" 2> /dev/null && {
    hold_lock
    return 0
  }
  pid="$(cat "$lock/pid" 2> /dev/null)"
  if [ -z "$pid" ]; then
    # Made by a start that has not written its process yet, unless it is more than a minute old.
    if [ -z "$(find "$lock" -maxdepth 0 -mmin +1 2> /dev/null)" ]; then
      say "the lock $lock names no process yet; leaving it alone"
      return 1
    fi
  elif [[ "$pid" =~ ^[0-9]+$ ]] && kill -0 "$pid" 2> /dev/null; then
    if [ ! -e "$lock/started" ]; then
      say "a release runs, as process $pid; leaving it alone"
      return 1
    fi
    started="$(cat "$lock/started" 2> /dev/null)"
    if [ -n "$started" ] && [ "$(started_of "$pid")" = "$started" ]; then
      say "a release runs, as process $pid; leaving it alone"
      return 1
    fi
    # The pid now names another process, as when a restart gives it to one.
    why="whose process id now names another process, started $(started_of "$pid"), not ${started:-unknown}"
  fi
  # Taken over by renaming it first, which only one start can do.
  mv "$lock" "$lock.stale.$$" 2> /dev/null || return 1
  rm -rf "$lock.stale.$$"
  say "took over the lock of process ${pid:-unknown}, $why"
  mkdir "$lock" 2> /dev/null || return 1
  hold_lock
}

# write_available: fetches origin main and writes `available`, or keeps it when the fetch fails.
write_available() {
  local running previous main merges
  if ! git fetch --quiet origin main < /dev/null > "$dir/.tmp.fetch.$$" 2>&1; then
    say "git fetch origin main failed, so available is kept as it was: $(tr '\n' ' ' < "$dir/.tmp.fetch.$$")"
    rm -f "$dir/.tmp.fetch.$$"
    return 1
  fi
  rm -f "$dir/.tmp.fetch.$$"
  if ! main="$(git rev-parse --verify --quiet 'origin/main^{commit}')" || [ -z "$main" ]; then
    say "origin/main is not a commit after fetching, so available is kept as it was"
    return 1
  fi
  running="$(running_commit)"
  previous="$(newest_released "$running")"
  merges=""
  if [ -n "$running" ]; then
    merges="$(git log --first-parent --format='%H %s' "$running..origin/main" < /dev/null)" ||
      say "git log $running..origin/main failed, so available lists no merges"
  fi
  {
    [ -n "$running" ] && echo "running $running"
    [ -n "$previous" ] && echo "previous $previous"
    echo "main $main"
    echo "checked $(now)"
    [ -n "$merges" ] && printf '%s\n' "$merges" | sed 's/^/merge /'
  } | put available
}

# refuse <commit> <message>: the request is answered in `status`, and nothing runs.
refuse() {
  local t
  t="$(now)"
  write_status failed "$1" "" "$t" "$t" "" "$2"
  say "refused the request: $2"
}

start() {
  local trigger request="$dir/request" text commit main previous work
  if [ -e "$request" ]; then
    trigger="a change: request is there"
  else
    trigger="the interval, or a change that removed request: there is none"
  fi
  say "started by $trigger"
  if [ ! -d "$dir" ]; then
    say "$dir does not exist; install-release-agent.sh install makes it"
    exit 1
  fi
  take_lock || exit 0
  trap 'rm -rf "$lock"' EXIT

  if [ "$(field status state)" = running ]; then
    commit="$(field status commit)"
    write_status failed "$commit" "$(field status step)" "$(field status started)" "$(now)" "" "$stopped_message"
    [ -n "$commit" ] && add_history "$commit" failed
    say "status said running, but no release runs: the program stopped during the release of ${commit:-a commit}"
  fi

  cd "$clone" || {
    say "cannot enter the clone $clone"
    exit 1
  }
  commit="$(running_commit)"
  if [ -n "$commit" ] && [ "$(newest_released)" != "$commit" ]; then
    add_history "$commit" released
    say "recorded $commit, released by hand, in history"
  fi
  write_available

  [ -e "$request" ] || [ -L "$request" ] || exit 0
  text=""
  if [ -f "$request" ] && [ ! -L "$request" ] && [ "$(wc -c < "$request")" -le 100 ]; then
    text="$(cat "$request")"
  fi
  rm -rf "$request"
  if ! [[ "$text" =~ ^release\ [0-9a-f]{40}$ ]]; then
    refuse "" "the request was not 'release <commit>' with the commit's 40 characters, so nothing was released"
    exit 0
  fi
  commit="${text#release }"
  main="$(field available main)"
  previous="$(field available previous)"
  if [ "$commit" != "$main" ] && [ "$commit" != "$previous" ]; then
    refuse "$commit" "$commit is neither the newest main, ${main:-not known}, nor the previous release, ${previous:-none}; release it over SSH with scripts/deploy/release.sh"
    exit 0
  fi

  work="$(mktemp -d)" || {
    refuse "$commit" "could not make a temporary folder for the release"
    exit 0
  }
  if ! cp "$clone/scripts/deploy/release-agent.sh" "$clone/scripts/deploy/release.sh" "$work/"; then
    rm -rf "$work"
    refuse "$commit" "could not copy release.sh from $clone"
    exit 0
  fi
  # The copy runs the release as this same process, so the lock still names it.
  trap - EXIT
  exec bash "$work/release-agent.sh" --run "$commit" "$work"
}

case "${1:-}" in
  "") start ;;
  --run)
    [ "$#" -eq 3 ] || exit 2
    run_release "$2" "$3"
    ;;
  *)
    echo "usage: bash scripts/deploy/release-agent.sh" >&2
    exit 2
    ;;
esac
