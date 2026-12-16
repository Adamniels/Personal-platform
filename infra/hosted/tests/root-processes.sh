#!/usr/bin/env bash
# The reading behind check.sh's no_container_runs_as_root: whether any process of each service
# runs as uid 0, read with `docker top <id> -o pid,uid`. See "check.sh" in infra/hosted/README.md.
#
#   bash infra/hosted/tests/root-processes.sh <service>=<container id> ...
#
# An empty id is a service that is not running. A container docker top lists no process for fails,
# so the check cannot pass by reading nothing. A service whose first reading has a process of uid 0
# is read again after ROOT_PROCESSES_WAIT seconds, 2 by default, and fails only for a pid that has
# uid 0 in both: a process that runs as root for a moment, such as Postgres's health check, which
# its image runs as root, is no failure; a service that runs as root stays, and is found. A service
# with no uid 0 in its first reading is not read again.
#
# For each service read it prints "     <service> runs as uid <uids>" on stderr. Each failure is
# printed on stdout, as <service>:<reason>, space separated, and the script exits 1 if there is
# any, 0 if none. Written for bash 3.2, the one macOS ships.
set -uo pipefail

wait="${ROOT_PROCESSES_WAIT:-2}"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
bad=""

# root_pids <file>: the pids of docker top's output with uid 0, one per line.
root_pids() { awk 'NR > 1 && $2 == "0" { print $1 }' "$1"; }

for pair in "$@"; do
  service="${pair%%=*}"
  id="${pair#*=}"
  if [ -z "$id" ]; then
    bad="$bad $service:not-running"
    continue
  fi
  if ! docker top "$id" -o pid,uid > "$tmp/first" 2>&1; then
    bad="$bad $service:$(tr -s ' \n' '_' < "$tmp/first")"
    continue
  fi
  uids="$(awk 'NR > 1 { print $2 }' "$tmp/first")"
  if [ -z "$uids" ]; then
    bad="$bad $service:no-process"
    continue
  fi
  echo "     $service runs as uid $(echo $uids | tr ' ' '\n' | sort -u | tr '\n' ' ')" >&2
  first="$(root_pids "$tmp/first")"
  [ -z "$first" ] && continue

  sleep "$wait"
  if ! docker top "$id" -o pid,uid > "$tmp/second" 2>&1; then
    bad="$bad $service:$(tr -s ' \n' '_' < "$tmp/second")"
    continue
  fi
  stayed=""
  for pid in $(root_pids "$tmp/second"); do
    for seen in $first; do
      [ "$pid" = "$seen" ] && stayed="$stayed $pid"
    done
  done
  if [ -n "$stayed" ]; then
    for pid in $stayed; do bad="$bad $service:uid-0-pid-$pid"; done
  else
    echo "     $service had uid 0 for a moment, pid $(echo $first), none of them after ${wait}s" >&2
  fi
done

if [ -n "$bad" ]; then
  echo "${bad# }"
  exit 1
fi
exit 0
