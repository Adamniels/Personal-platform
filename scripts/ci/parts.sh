#!/usr/bin/env bash
# How many jobs a long suite runs in, as the JSON list a matrix of parts takes, `[1,2,3,4]` or `[1]`.
#
#   bash scripts/ci/parts.sh dotnet <service dir> <selection>   a C# service's tests
#   bash scripts/ci/parts.sh e2e <tests>                       the browser tests
#
# The selection is what scripts/ci/dotnet-tests.sh pick prints for the service, and the tests what
# ci.yml passes e2e.yml: `all`, `none`, or the files scripts/dev/e2e-scope.sh picked, separated by
# spaces. A long run is divided, a short one is one job, since each part pays for its own setup:
#   dotnet   the parts the table below gives the service, when the selection is `all` or runs a
#            test project whole, and one for tests picked by class
#   e2e      four parts for the whole suite, or when a file a service below names in its manifest
#            entry's "e2e" globs is picked, and one for the rest, `none` among them
# Each part divides what it runs for itself, dotnet-tests.sh run --part and pytest --part, so the
# list here only says how many there are. Used by ci.yml's `changes` job. Needs jq.
# Exit codes: 0 ok, 1 when the manifest cannot be read, 2 usage.
set -uo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
root="$(cd "$here/../.." && pwd -P)"
manifest="$root/infra/services.json"

usage() {
  echo "usage: parts.sh dotnet <service dir> <selection> | e2e <tests>" >&2
  exit 2
}

# dotnet_parts <service dir>: the parts a C# service's long run takes. Dev flow's tests are the
# longest, about 12 minutes on one runner on 2026-12-13; a service not listed is one job.
dotnet_parts() {
  case "$1" in
    devflow) echo 4 ;;
    *) echo 1 ;;
  esac
}

# The services whose browser tests make a pick long, and the parts it then takes.
E2E_LONG="devflow"
E2E_PARTS=4

# list <n>: [1,...,n].
list() { seq 1 "$1" | paste -sd, - | sed 's/^/[/; s/$/]/'; }

case "${1:-}" in
  dotnet)
    [ "$#" = 3 ] && [ -n "$3" ] || usage
    [ -d "$root/$2" ] || { echo "parts: no folder $2" >&2; exit 2; }
    n="$(dotnet_parts "$2")"
    whole=0
    for item in $3; do
      case "$item" in *:*) ;; *) whole=1 ;; esac
    done
    [ "$whole" = 1 ] || n=1
    list "$n"
    ;;
  e2e)
    [ "$#" = 2 ] && [ -n "$2" ] || usage
    n=1
    if [ "$2" = all ]; then
      n="$E2E_PARTS"
    elif [ "$2" != none ]; then
      for name in $E2E_LONG; do
        globs="$(jq -r --arg n "$name" '.services[] | select(.name == $n) | .e2e // empty | .[]' "$manifest")" ||
          { echo "parts: cannot read $manifest" >&2; exit 1; }
        set -f
        for f in $2; do
          for glob in $globs; do
            # shellcheck disable=SC2254
            case "$f" in $glob) n="$E2E_PARTS" ;; esac
          done
        done
        set +f
      done
    fi
    list "$n"
    ;;
  *) usage ;;
esac
