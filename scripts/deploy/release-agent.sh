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
#   1. takes the lock, `running.lock` made by mkdir in the folder, naming this process. A lock whose
#      process still runs is left alone, and the start changes nothing. One whose process is gone is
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
#      at each `==>` and `release:` line, and a line in `history` when it ends.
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

# --- A start. -------------------------------------------------------------------------------------

# take_lock: holds the lock for this process, or returns 1 when another process holds it.
take_lock() {
  local pid
  mkdir "$lock" 2> /dev/null && {
    echo "$$" > "$lock/pid"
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
    say "a release runs, as process $pid; leaving it alone"
    return 1
  fi
  # Taken over by renaming it first, which only one start can do.
  mv "$lock" "$lock.stale.$$" 2> /dev/null || return 1
  rm -rf "$lock.stale.$$"
  say "took over the lock of process ${pid:-unknown}, which is gone"
  mkdir "$lock" 2> /dev/null || return 1
  echo "$$" > "$lock/pid"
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

  say "took the request for $commit"
}

case "${1:-}" in
  "") start ;;
  *)
    echo "usage: bash scripts/deploy/release-agent.sh" >&2
    exit 2
    ;;
esac
