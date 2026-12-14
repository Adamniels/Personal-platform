#!/usr/bin/env bash
# Reads changed paths on stdin, one per line, and prints the e2e test files a change runs, one per
# line relative to e2e/, or the single line `all` for the whole suite. Nothing printed means no
# test reaches the change, and only the suite's lint runs. CI's e2e job, through ci.yml, Dev flow's
# check, .devflow/check.sh, and the gate, scripts/dev/gate.sh, all run what this picks, so the
# worker and CI choose the same tests; a full run, a feature's pull request into main or the
# nightly run, runs the whole suite without asking. See "The check and the gate" in
# High-level/docs/agent-workflow.md.
#
#   git diff --name-only <base> | bash scripts/dev/e2e-scope.sh [--worker]
#
# --worker reads the paths as the check does, and is passed on to changed-areas.sh, where a change
# under .devflow/ runs everything. The tests are chosen by whole files, never by single tests.
#
# Each path is first put to scripts/ci/changed-areas.sh: one that does not set e2e there adds nothing,
# so the two never disagree about what reaches e2e. One that does adds:
#   e2e/tests/<file>.py   that file, when it still exists: the card's own acceptance tests are here
#   a service's folder    the files its manifest entry's "e2e" globs match, and SHARED below; a service
#                         with no "e2e" field adds all, as the core does, since every test signs in
#                         through it. Its page, its web/, adds the same and every other file that
#                         opens the page and takes a picture, such as the shell's test_nav.py, so a
#                         change to a page always runs the tests that photograph it, which Dev flow
#                         shows (#615). See add_openers below.
#   contracts/<folder>/   the same for each service changed-areas.sh runs for it, the services that
#                         read it: Review's and Dev flow's folders pick that service's files and the
#                         shared ones, and token/ and display/, which the core reads, all
#   anything else         all: e2e's conftest.py and helpers, design/, libs/, infra/, a workflow, the
#                         manifest and a path no rule names reach every page
# all wins over any list. Needs jq.
# Exit codes: 0 ok, 1 when changed-areas.sh or the manifest cannot be read, 2 for a usage error.
set -uo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
root="$(cd "$here/../.." && pwd -P)"
manifest="$root/infra/services.json"

flag=""
case "${1:-}" in
  "") ;;
  --worker) flag=--worker ;;
  *) echo "usage: e2e-scope.sh [--worker] < paths" >&2; exit 2 ;;
esac

# Every page and every feature's card: test_look.py checks each page of the platform, and
# test_front_page.py renders every feature's front page card, so any service can break them.
SHARED="tests/test_look.py tests/test_front_page.py"

# "<dir> <name> <area>" per service, for the folder match and a contract's readers.
services="$(jq -r '.services[] | "\(.dir) \(.name) \(.area)"' "$manifest")" || { echo "e2e-scope: cannot read $manifest" >&2; exit 1; }

all=0
picked=""
add() { picked="$picked$1"$'\n'; }
# add_globs <service name>: the files its globs match, or all when it has none.
add_globs() {
  local globs glob f
  globs="$(jq -r --arg n "$1" '.services[] | select(.name == $n) | .e2e // empty | .[]' "$manifest")" \
    || { echo "e2e-scope: cannot read $manifest" >&2; exit 1; }
  if [ -z "$globs" ]; then all=1; return; fi
  for glob in $globs $SHARED; do
    for f in "$root"/e2e/$glob; do
      [ -f "$f" ] && add "${f#"$root"/e2e/}"
    done
  done
}

# add_openers <service name>: every test file that opens the service's page and takes a picture,
# wherever it lives, such as test_nav.py, which opens each service's page around the shell. A
# file opens the page when it has the route, /<name>, as a string, alone or with a page's path,
# a query or a fragment after it; a call to the service's api, /<name>/api/..., does not count.
add_openers() {
  local f
  for f in "$root"/e2e/tests/*.py; do
    [ -f "$f" ] && grep -q 'capture(' "$f" || continue
    grep -oE "[\"'\`]/$1([\"'\`?#/][^\"'\`]*)?([\"'\`]|\$)" "$f" | grep -qvE "^.?/$1/api([^[:alnum:]_-]|\$)" \
      && add "${f#"$root"/e2e/}"
  done
}

while IFS= read -r path || [ -n "$path" ]; do
  [ -n "$path" ] || continue
  areas="$(printf '%s\n' "$path" | bash "$root/scripts/ci/changed-areas.sh" $flag 2> /dev/null)" \
    || { echo "e2e-scope: changed-areas.sh failed on $path" >&2; exit 1; }
  grep -qx 'e2e=true' <<<"$areas" || continue
  case "$path" in
    e2e/tests/*.py)
      [ -f "$root/$path" ] && add "${path#e2e/}"
      continue
      ;;
  esac
  case "$path" in
    # Who reads a contract: each service changed-areas.sh runs for it, by its area or, for a C#
    # service, in dotnet_services.
    contracts/*/*)
      readers="$(sed -n 's/^dotnet_services=//p' <<<"$areas" | jq -r '.[].name')" \
        || { echo "e2e-scope: cannot read dotnet_services for $path" >&2; exit 1; }
      while read -r dir name area; do
        [ "$area" != dotnet ] && grep -qx "$area=true" <<<"$areas" && readers="$readers"$'\n'"$name"
      done <<<"$services"
      [ -n "$readers" ] || all=1
      for name in $readers; do add_globs "$name"; done
      continue
      ;;
  esac
  service="" page=0
  while read -r dir name area; do
    case "$path" in "$dir"/*) service="$name" page=0 ;; esac
    case "$path" in "$dir"/web/*) page=1 ;; esac
  done <<<"$services"
  if [ -z "$service" ]; then all=1; continue; fi
  add_globs "$service"
  [ "$page" = 1 ] && add_openers "$service"
done

if [ "$all" = 1 ]; then
  echo all
else
  printf '%s' "$picked" | grep -v '^$' | sort -u
fi
exit 0
