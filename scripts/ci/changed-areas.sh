#!/usr/bin/env bash
# Reads changed paths on stdin, one per line, and prints which CI areas they touch as seven
# `area=true|false` lines, one `dotnet_services=<JSON array>` line and one `hosted=true|false` line,
# ready for $GITHUB_OUTPUT. With --all it reads nothing and prints every area true, every C#
# service and hosted true, for a run with no diff to read. With --worker it reads the paths as
# Dev flow's check, .devflow/check.sh, does: a change under .devflow/ runs everything, since the
# check itself changed. scripts/dev/e2e-scope.sh takes the same flag.
#
# A change runs only the parts of the platform it can break. Every path is named by a rule below,
# and a path no rule names runs everything, said on stderr, so a new folder is checked in full
# until it has a rule of its own; changed-areas.test.sh fails for any tracked file no rule names.
#
#   documentation nothing reads  nothing: docs/, High-level/, desk/, a service's docs/, and the
#                                README of devflow/, review/, agents/, notifications/, e2e/,
#                                contracts/, infra/, infra/hosted/, libs/dotnet/ and demo/. The
#                                READMEs of canary/, Brain/ and libs/python/platform-auth/ are read
#                                by their pyproject.toml, so they run as their folder does.
#   a service's folder           its area and e2e, the folders and areas read from the manifest
#                                through scripts/dev/services.sh; a C# service, its own C# tests.
#                                A C# service's page, its web/, runs web and e2e and leaves the
#                                service out; the pages of the core, canary and the brain run their
#                                service too. A C# service's tests/, and Dev flow's worker and
#                                machine programs, src/DevFlow.Worker/ and src/DevFlow.Machine/,
#                                run their C# tests and set no e2e: the platform e2e starts never
#                                runs them. Which C# tests run is scripts/ci/dotnet-tests.sh's.
#   a frontend                   web and e2e: a folder named web one level under the top, as
#                                frontends.sh lists them. It names no path by itself, so a new
#                                folder's web/ still runs everything.
#   contracts/<folder>/          who reads it. token/: the core, canary, the brain, the libraries,
#                                every C# service and e2e. display/: the core, canary, every C#
#                                service and e2e. brain/: the brain, Review, web and e2e. review/
#                                and devflow/: that service, web and e2e. github/: Dev flow alone.
#                                notifications/: the notification service, Dev flow, web and e2e.
#   infra/services.json          everything, so a pull request cannot drop or rename its own
#                                service to skip its checks
#   infra/postgres/              the core, the brain, every C# service and e2e, whose jobs each run
#                                their database setup script; elsewhere in infra/, e2e
#   libs/dotnet/                 the libraries, every C# service and e2e; elsewhere in libs/, the
#                                libraries, canary, the brain and e2e
#   design/                      web and e2e, except design/reference/, which nothing builds or
#                                serves
#   e2e/                         e2e
#   demo/                        e2e: its suite collects demo/tests, and a whole run of it tries
#                                .devflow/start.test.sh, which runs demo/seed
#   scripts/, .claude/, AGENTS.md, CLAUDE.md
#                                scripts, whose tests hold what steers the agents
#   .devflow/                    scripts and Dev flow's C# tests, which read it; with --worker,
#                                everything
#   .github/workflows/<file>     its own area and scripts: core.yml the core, canary.yml canary,
#                                brain.yml the brain, libs.yml the libraries, web.yml web, e2e.yml
#                                e2e, dotnet.yml every C# service, hosted.yml hosted. nightly.yml
#                                scripts alone. ci.yml, and a workflow no rule names, everything.
#   .dockerignore, .gitignore    hosted, below, and nothing
#
# Which browser tests e2e runs is scripts/dev/e2e-scope.sh's, for CI and the check alike.
#
# dotnet_services lists each C# service, an entry with "language": "dotnet" and area "dotnet",
# that a rule above runs, as the objects services.sh dotnet-services prints, in manifest order;
# `[]` when none. ci.yml runs .github/workflows/dotnet.yml once for each.
#
# hosted says whether the change reaches what the hosted images are built from, so ci.yml runs
# .github/workflows/hosted.yml, which runs infra/hosted/check.sh. It is true for a change under
# infra/hosted/, scripts/deploy/ or infra/postgres/, to hosted.yml or infra/services.json, to any
# file named Dockerfile or .dockerignore, to any dependency manifest, lockfile or toolchain pin,
# wherever it is, and whenever everything runs. Source code alone leaves it false: an image that
# breaks from a source change alone, such as a new file a service reads that its Dockerfile does
# not copy, is found at the next release, which then changes nothing. See infra/hosted/README.md.
#
# Used by the `changes` job in ci.yml, by .devflow/check.sh, by scripts/dev/gate.sh and by
# scripts/dev/e2e-scope.sh.
set -uo pipefail

here="$(cd "$(dirname "$0")" && pwd)"

all=false worker=false
case "${1:-}" in
  "") ;;
  --all) all=true ;;
  --worker) worker=true ;;
  *) echo "usage: changed-areas.sh [--all | --worker] < paths" >&2; exit 2 ;;
esac

# "<dir> <area>" per service, and one JSON object per C# service. Read before any output, so a
# manifest that cannot be read fails the job instead of printing areas that read as "nothing
# changed".
if ! services="$(bash "$here/../dev/services.sh" areas)" || [ -z "$services" ] ||
  ! dotnet_entries="$(bash "$here/../dev/services.sh" dotnet-services)"; then
  echo "changed-areas: cannot read the services from infra/services.json" >&2
  exit 1
fi
dotnet_dirs=() dotnet_names=()
while IFS= read -r entry; do
  [ -n "$entry" ] || continue
  dotnet_dirs+=("$(printf '%s' "$entry" | jq -r .dir)")
  dotnet_names+=("$(printf '%s' "$entry" | jq -r .name)")
done <<< "$dotnet_entries"
# One true|false per C# service, in manifest order.
dotnet_set=()
for _ in "${dotnet_dirs[@]+"${dotnet_dirs[@]}"}"; do dotnet_set+=(false); done

core=false canary=false brain=false libs=false scripts=false web=false e2e=false hosted=false

every_dotnet() {
  local i
  for i in "${!dotnet_set[@]}"; do dotnet_set[i]=true; done
}

# one_dotnet <name>: the C# service of that name, or fails for one the manifest does not list, so
# a renamed service is not silently left unchecked.
one_dotnet() {
  local i
  for i in "${!dotnet_names[@]}"; do
    if [ "${dotnet_names[i]}" = "$1" ]; then dotnet_set[i]=true; return; fi
  done
  echo "changed-areas: a rule names the C# service $1, which infra/services.json does not list" >&2
  exit 1
}

everything() {
  core=true canary=true brain=true libs=true scripts=true web=true e2e=true hosted=true
  every_dotnet
}

# set_area <area>: sets it, or fails for an area this script does not print. A C# service's area,
# dotnet, sets none of the seven: which C# services run is dotnet_services, set by the caller.
set_area() {
  case "$1" in
    core) core=true ;;
    canary) canary=true ;;
    brain) brain=true ;;
    dotnet) ;;
    *) echo "changed-areas: infra/services.json names area $1, which this script does not print" >&2; exit 1 ;;
  esac
}

# off_stack <path> <dir> <area>: whether the path is a C# service's that the platform e2e starts
# never runs, so its change sets no e2e: the service's tests, and Dev flow's worker and machine
# programs, which run on machines of their own and which the service does not reference.
off_stack() {
  [ "$3" = dotnet ] || return 1
  case "$1" in
    "$2"/tests/* | devflow/src/DevFlow.Worker/* | devflow/src/DevFlow.Machine/*) return 0 ;;
  esac
  return 1
}

# A path whose rule runs everything, or that no rule names. Everything is set once all are read.
unnamed=false

# place <path>: sets what the path reaches, and whether a rule names it.
place() {
  local path="$1" named=false doc=false dir area i
  # Documentation nothing reads.
  case "$path" in
    docs/* | High-level/* | desk/* | \
      devflow/README.md | review/README.md | agents/README.md | notifications/README.md | \
      e2e/README.md | contracts/README.md | \
      infra/README.md | infra/hosted/README.md | libs/dotnet/README.md | demo/README.md) doc=true ;;
  esac
  while read -r dir area; do
    case "$path" in "$dir"/docs/*) doc=true ;; esac
  done <<< "$services"

  if [ "$doc" = true ]; then
    named=true
  else
    # A service's own folder, and a C# service's own C# tests, except a C# service's page.
    while read -r dir area; do
      case "$path" in
        "$dir"/web/*) [ "$area" = dotnet ] && { named=true; continue; } ;;
      esac
      case "$path" in
        "$dir"/*) set_area "$area"; named=true; off_stack "$path" "$dir" "$area" || e2e=true ;;
      esac
    done <<< "$services"
    for i in "${!dotnet_dirs[@]}"; do
      case "$path" in
        "${dotnet_dirs[i]}"/web/*) ;;
        "${dotnet_dirs[i]}"/*) dotnet_set[i]=true ;;
      esac
    done

    case "$path" in
      infra/services.json) unnamed=true; named=true ;;
      # Every service's job with a database runs its setup script on one instance, so any may break.
      infra/postgres/*) core=true; brain=true; e2e=true; every_dotnet; named=true ;;
      infra/*) e2e=true; named=true ;;
      # The C# library: every C# service uses it, and no Python service can.
      libs/dotnet/*) libs=true; e2e=true; every_dotnet; named=true ;;
      libs/*) libs=true; canary=true; brain=true; e2e=true; named=true ;;
      # The libraries test against the token's fixtures too.
      contracts/token/*) core=true; canary=true; brain=true; libs=true; e2e=true; every_dotnet; named=true ;;
      contracts/display/*) core=true; canary=true; e2e=true; every_dotnet; named=true ;;
      contracts/brain/*) brain=true; one_dotnet review; web=true; e2e=true; named=true ;;
      contracts/review/*) one_dotnet review; web=true; e2e=true; named=true ;;
      contracts/devflow/*) one_dotnet devflow; web=true; e2e=true; named=true ;;
      contracts/github/*) one_dotnet devflow; named=true ;;
      # The notification service serves it, and Dev flow, the first C# source, calls it.
      contracts/notifications/*) one_dotnet notifications; one_dotnet devflow; web=true; e2e=true; named=true ;;
      scripts/* | .claude/* | AGENTS.md | CLAUDE.md) scripts=true; named=true ;;
      .devflow/*)
        if [ "$worker" = true ]; then unnamed=true; else scripts=true; one_dotnet devflow; fi
        named=true
        ;;
      .github/workflows/*)
        named=true
        case "${path#.github/workflows/}" in
          core.yml) core=true; scripts=true ;;
          canary.yml) canary=true; scripts=true ;;
          brain.yml) brain=true; scripts=true ;;
          libs.yml) libs=true; scripts=true ;;
          web.yml) web=true; scripts=true ;;
          e2e.yml) e2e=true; scripts=true ;;
          dotnet.yml) every_dotnet; scripts=true ;;
          hosted.yml) hosted=true; scripts=true ;;
          nightly.yml) scripts=true ;;
          # ci.yml decides what every other job runs.
          *) unnamed=true ;;
        esac
        ;;
      design/reference/*) named=true ;;
      design/*) web=true; e2e=true; named=true ;;
      e2e/*) e2e=true; named=true ;;
      # The seed's tests run with e2e's suite, and its start test with e2e's whole run.
      demo/*) e2e=true; named=true ;;
      .dockerignore | .gitignore) named=true ;;
    esac
  fi

  # A service's frontend: exactly one folder, then web/.
  if [[ "$path" =~ ^[^/]+/web/ ]]; then
    web=true; e2e=true
  fi
  # What the hosted images are built from, which no documentation is.
  if [ "$doc" = false ]; then
    case "$path" in
      infra/hosted/* | scripts/deploy/* | infra/postgres/* | infra/services.json) hosted=true ;;
    esac
    case "${path##*/}" in
      Dockerfile | .dockerignore | Cargo.toml | Cargo.lock | rust-toolchain.toml | pyproject.toml | uv.lock | \
        .python-version | package.json | package-lock.json | .node-version | *.csproj | \
      Directory.Packages.props | Directory.Build.props | packages.lock.json | global.json) hosted=true ;;
    esac
  fi

  if [ "$named" = false ]; then
    echo "changed-areas: no rule names $path, so everything runs" >&2
    unnamed=true
  fi
}

if [ "$all" = true ]; then
  everything
else
  while IFS= read -r path || [ -n "$path" ]; do
    [ -n "$path" ] && place "$path"
  done
  [ "$unnamed" = true ] && everything
fi

# The chosen C# services' objects, as one compact array.
chosen="$(
  i=0
  while IFS= read -r entry; do
    [ -z "$entry" ] && continue
    [ "${dotnet_set[i]}" = true ] && printf '%s\n' "$entry"
    i=$((i + 1))
  done <<< "$dotnet_entries"
)"
if ! dotnet_services="$(printf '%s' "$chosen" | jq -cs .)"; then
  echo "changed-areas: cannot write dotnet_services" >&2
  exit 1
fi

echo "core=$core"
echo "canary=$canary"
echo "brain=$brain"
echo "libs=$libs"
echo "scripts=$scripts"
echo "web=$web"
echo "e2e=$e2e"
echo "dotnet_services=$dotnet_services"
echo "hosted=$hosted"
