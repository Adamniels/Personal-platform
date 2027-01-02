#!/usr/bin/env bash
# Dev flow's check of a card: what CI's ci.yml runs for the change, in one worker, without
# containers. The steps of each area are those of its workflow under .github/workflows/, as
# scripts/dev/gate.sh runs them on the Mac mini, against a throwaway Postgres 18 started here, and
# e2e behind a Caddy started here at https://localhost:9443 rather than in compose at
# https://platform.test. hosted, which builds and runs the images, is not run: CI on GitHub runs it.
#
# What runs. With DEVFLOW_BASE_COMMIT, the paths the card changed since it are put to the
# project's own scoping, the same CI's ci.yml uses: the areas to scripts/ci/changed-areas.sh, the
# browser tests to scripts/dev/e2e-scope.sh and each C# service's tests to
# scripts/ci/dotnet-tests.sh, all with --worker, which runs everything for a change under
# .devflow/, since the check itself changed. Every rule for a path lives in those three scripts,
# never here, so the worker and CI choose the same; a path no rule names runs everything there.
# An empty diff runs everything, and so does a run without DEVFLOW_BASE_COMMIT or with one the
# clone does not have, on the check of the recipe and a trial. Every area runs even after one
# fails, as CI's jobs do.
#
# How it runs. First the setup, what two areas would both do, done once: every frontend built,
# every C# solution an area or e2e needs restored and built, and every service's migrations an area
# or e2e needs run, so nothing is built twice at once into the same folder and no database migrated
# by two at once; the areas then leave those steps out. When e2e runs, the core then runs alone, in
# lane 0, since e2e's `cargo run` shares the core's CARGO_TARGET_DIR: beside the core's build, in
# the check of #657 on 2026-12-20, e2e's first tests failed twice, the core's area taking 679 s.
# Then the areas, in two lanes, by scripts/dev/check-lanes.sh: the core when e2e does not run,
# canary, the brain, the libraries and the C# services in one, the scripts, the frontends and e2e in
# the other, each lane in this order, both on the one Postgres.
# The lanes run in turn, and at once only with LANES_AT_ONCE=1 and a worker's own memory limit of
# at least 12 GiB; they also run in turn after a failed setup, when each area does its own setup
# again. At once, the checks of #726 and #750, on 2026-12-27 and 2026-12-28, each failed twice on
# tests the card did not touch, Postgres connections and page loads timing out and the browser
# crashing at a load up to 33 on 8 processors, so Dev flow stopped both cards, an hour lost each
# and every card after them held back, while the same check in turn passed: a check must fail only
# when the work is wrong, and in turn costs about 3 minutes, 923 s against 754 s below. A failed
# core stops no lane. A line is printed as each area starts and ends, an area's output when it
# passes, and the failed areas' output last, then a line per area, the setup first, as
# "ok e2e (513s, peak <n> GiB, 5.1 with files)", and last "peak of the check: <n> GiB, 6.3 with
# files". The pictures in e2e/screenshots/ are emptied once, before the lanes part.
# When e2e runs its whole suite, the tests of Dev flow's start, .devflow/start.test.sh, run after
# the lanes, alone, since they start the platform themselves on the ports e2e's holds.
#
# The peak. Each line's peak is two numbers, the most memory the whole worker used while that step
# ran, the setup or an area, sampled from its cgroup once a second by scripts/dev/check-lanes.sh,
# and the last line's the highest of each of them all, in GiB. The first is what its processes
# needed, anon and shmem in memory.stat, Postgres' shared buffers among them; the second, "with
# files", is memory.current, which counts the page cache too, the files the kernel gives back when
# something else needs the room, and shows whether the limit was reached. The memory per worker is
# chosen from the first. It is the worker's, not the step's alone: the agent, Postgres and what an
# earlier step left running count too, and with LANES_AT_ONCE=1 it is both lanes together. A spike
# shorter than a second can be missed. Without memory.stat only the second is said, and without a
# cgroup file, on a laptop, the peaks are left out. It says where the memory goes so the check can
# be brought back under a worker's limit; it changes nothing in how the check runs.
#
# What it takes. A full check on 2026-12-14, on a worker with 6 GiB and 8 processors, took 754 s
# with the lanes at once and 923 s in turn. The processors limit it: while Dev flow's C# tests and
# e2e run side by side, the two longest areas, the worker used 7 of its 8 processors at a load of
# 20 to 37, and the same work cost 4,640 processor seconds against 3,722 in turn, so each took
# about half again as long, 513 s against 341 s and 581 s against 334 s. The memory peaked at the
# 6 GiB limit, about 5.2 GiB of it the two areas', with up to 800 MiB swapped, as in turn, where
# the core's build does the same. On 2026-12-28, on a worker of 6 GiB with no swap, the kernel
# killed 59 processes at that limit, browsers among them, and e2e and Dev flow's tests failed;
# and on 2026-12-30, on a worker of 8 GiB with no swap, it killed 7, and five browser tests
# failed; hence the 12 GiB that LANES_AT_ONCE=1 needs, a worker of 6 or 8 GiB running the lanes
# in turn even when asked. On 2026-12-20, on a worker of 6 GiB, with the core compiled anew, a
# full check took 832 s with the core beside the lanes and 820 s with it alone first: the core
# took 87 s and 77 s, and lane 1, with Dev flow's 556 s, is the longer either way, so the core
# first cost no time that could be measured.
#
#   bash .devflow/check.sh
#
# Exit codes: 0 every area passed, 1 one failed or the setup did.
set -uo pipefail

cd "$(dirname "$0")/.." || exit 1
. .devflow/lib.sh
. scripts/dev/check-lanes.sh

logs="$(mktemp -d /tmp/devflow-check.XXXXXX)"
finish() {
  lanes_stop
  stop_started
  free_ports > /dev/null 2>&1
  pg_stop
}
trap finish EXIT
trap 'exit 1' INT TERM

# --- What changed -----------------------------------------------------------------------------
all=0
base="${DEVFLOW_BASE_COMMIT:-}"
paths=""
if [ -z "$base" ]; then
  echo "check: no DEVFLOW_BASE_COMMIT, so everything runs"
  all=1
elif ! git cat-file -e "$base^{commit}" 2> /dev/null; then
  echo "check: DEVFLOW_BASE_COMMIT $base is not in the clone, so everything runs"
  all=1
elif ! paths="$(git -c core.quotepath=false diff --name-only --no-renames "$base" HEAD)"; then
  echo "check: cannot list the changed paths, so everything runs"
  all=1
elif [ -z "$paths" ]; then
  echo "check: nothing changed since $base, so everything runs"
  all=1
fi

if [ "$all" = 1 ]; then
  areas="$(bash scripts/ci/changed-areas.sh --all)" || { echo "check: changed-areas.sh failed"; exit 1; }
  scope=all
else
  areas="$(printf '%s\n' "$paths" | bash scripts/ci/changed-areas.sh --worker)" || { echo "check: changed-areas.sh failed"; exit 1; }
  scope=""
  if grep -q '^e2e=true$' <<< "$areas"; then
    scope="$(printf '%s\n' "$paths" | bash scripts/dev/e2e-scope.sh --worker | tr '\n' ' ' | sed 's/ $//')" \
      || { echo "check: e2e-scope.sh failed"; exit 1; }
  fi
fi
area() { grep "^$1=" <<< "$areas" | cut -d= -f2-; }
echo "check: areas"
printf '%s\n' "$areas" | sed 's/^/  /'
[ "$(area e2e)" = true ] && echo "check: e2e runs ${scope:-no test, only its lint}"

# --- The areas, each the steps of its workflow ------------------------------------------------
core_area() {
  local want have
  want="$(sed -n -E 's/.*cargo install sqlx-cli --version ([0-9.]+).*/\1/p' .github/workflows/core.yml | head -n 1)"
  export CORE_APP_DATABASE_URL="postgres://core_app:$(pw CORE_APP_PASSWORD)@127.0.0.1:5432/core"
  cd Core
  run cargo fmt --check
  [ "$prepared" = 1 ] || (cd "$root" && run bash scripts/dev/services.sh run core migrate)
  run cargo clippy --locked --all-targets -- -D warnings
  (export CORE_TEST_ADMIN_DATABASE_URL="$(admin_url)"; run cargo test --locked)
  (
    export CORE_OWNER_DATABASE_URL="postgres://core_owner:$(pw CORE_OWNER_PASSWORD)@127.0.0.1:5432/core"
    run cargo test --locked --test app_roles -- --ignored
  )
  # The version core.yml installs; the recipe's, unless the workflow has moved on.
  have="$(cargo sqlx --version 2> /dev/null | awk '{ print $NF }')"
  if [ -n "$want" ] && [ "$have" != "$want" ]; then
    run cargo install sqlx-cli --version "$want" --locked --no-default-features --features postgres,sqlx-toml
  fi
  run cargo sqlx prepare --check -- --all-targets --locked
}

canary_area() {
  cd canary
  run uv run ruff check
  run uv run ruff format --check
  run uv run pytest
}

brain_area() {
  export BRAIN_APP_DATABASE_URL="postgres://brain_app:$(pw BRAIN_APP_PASSWORD)@127.0.0.1:5432/brain"
  [ "$prepared" = 1 ] || run bash scripts/dev/services.sh run brain migrate
  cd Brain
  run uv run ruff check
  run uv run ruff format --check
  run uv run mypy
  (export BRAIN_TEST_ADMIN_DATABASE_URL="$(admin_url)"; run uv run pytest)
}

# The steps in a folder are joined with &&: bash ignores set -e inside `( ... ) || ...`, so without
# it only the last one could fail the area.
libs_area() {
  local dir status=0 found=0
  for dir in libs/python/*/; do
    [ -f "$dir/pyproject.toml" ] || continue
    found=1
    (
      cd "$dir" &&
        run uv run ruff check &&
        run uv run ruff format --check &&
        run uv run mypy &&
        run uv run pytest
    ) || status=1
  done
  for dir in libs/dotnet/*/; do
    ls "$dir"*.slnx > /dev/null 2>&1 || continue
    found=1
    (
      cd "$dir" &&
        { [ "$prepared" = 1 ] || [ ! -f .config/dotnet-tools.json ] || run dotnet tool restore; } &&
        { [ "$prepared" = 1 ] || run dotnet restore --locked-mode; } &&
        run dotnet format --verify-no-changes --no-restore &&
        { [ "$prepared" = 1 ] || run dotnet build --no-restore -c Release; } &&
        run dotnet test --no-build --no-restore -c Release
    ) || status=1
  done
  [ "$found" = 1 ] || echo "no library under libs/, nothing to check"
  return "$status"
}

# dotnet_area <one object of changed-areas.sh's dotnet_services> <the tests dotnet-tests.sh picked>,
# as dotnet.yml.
dotnet_area() {
  local json="$1" tests="$2" name dir app_var admin
  field() { jq -r ".$1" <<< "$json"; }
  name="$(field name)" dir="$(field dir)"
  if [ "$(field postgres)" = true ]; then
    admin="$(printf '%s' "$name" | tr '[:lower:]-' '[:upper:]_')_TEST_ADMIN_DATABASE_URL"
    app_var="$(field app_url)"
    if [ -n "$app_var" ]; then
      export "$app_var=postgres://$(field app):$(pw "$(field app_password)")@127.0.0.1:5432/$(field database)"
    fi
  fi
  cd "$dir"
  if [ "$prepared" != 1 ]; then
    if [ -f .config/dotnet-tools.json ]; then run dotnet tool restore; fi
    run dotnet restore --locked-mode
  fi
  run dotnet format --verify-no-changes --no-restore
  [ "$prepared" = 1 ] || run dotnet build --no-restore -c Release
  if [ "$(field postgres)" = true ]; then
    [ "$prepared" = 1 ] || (cd "$root" && run bash scripts/dev/services.sh run "$name" migrate)
    export "$admin=$(admin_url)"
  fi
  # One process, as CI's parts are not: on 2026-12-14, on a worker of 8 processors, Dev flow's
  # tests in four at once by `run --part` took 241 s alone against 283 s, but in the check, beside
  # e2e, the check took 913 s against 754 s, at a load of 60, and a timed test and a browser test
  # failed. The processors are already full while the lanes run.
  run bash "$root/scripts/ci/dotnet-tests.sh" run "$tests"
}

scripts_area() {
  local t status=0
  for t in $(find scripts -name '*.test.sh' | sort); do
    run bash "$t" || status=1
  done
  return "$status"
}

# Joined with && for the same reason as libs_area.
web_area() {
  local dir status=0
  for dir in $(bash scripts/ci/frontends.sh); do
    (
      cd "$dir" &&
        { [ "$prepared" = 1 ] || run npm ci; } &&
        run npx biome ci . &&
        run npx tsc --noEmit &&
        run npx vitest run &&
        { [ "$prepared" = 1 ] || run npm run build; }
    ) || { echo "FAILED $dir"; status=1; }
  done
  return "$status"
}

# e2e_area <scope>: e2e.yml against the platform started here, the files e2e-scope.sh picked, all,
# or none, when only the suite's lint runs, as gate.sh does.
e2e_area() {
  local origin=https://localhost:9443 ready=""
  trap stop_started EXIT
  if [ "$prepared" = 1 ]; then
    ready="--built --migrated"
  else
    case "$passed" in *" web "*) ready=--built ;; esac
  fi
  # The front page waits 3000 ms for each feature's display data here, not the product's 500, so a
  # busy worker answering late does not fail a test of what Home shows. Only the check's stack sets
  # it: platform_up writes the same Core/.env for start.sh, whose stack keeps 500 ms. See "What a
  # feature exposes for the front page" in Core/docs/core-architecture.md.
  export CORE_DISPLAY_DEADLINE_MS=3000
  # The core reads Settings › Release from a folder of this check's own, which the suite writes the
  # release program's files in, see "The release page" in Core/docs/core-architecture.md.
  mkdir -p "$logs/releases"
  export CORE_RELEASES_DIR="$logs/releases" E2E_RELEASES_DIR="$logs/releases"
  # shellcheck disable=SC2086
  platform_up "$origin" "$origin" "$logs" $ready
  cd e2e
  run uv run playwright install chromium
  # The files, as e2e.yml runs them: none for `all`, the whole suite.
  local files=""
  case "$1" in
    all) ;;
    "") echo "== no e2e test reaches this change" ;;
    *) files="$1" ;;
  esac
  # shellcheck disable=SC2086
  [ -z "$1" ] || run uv run pytest $files --base-url "$origin"
  run uv run ruff check
  run uv run ruff format --check
}

failed=0 passed=" " prepared=0
# run_area <name> <function> [args...]: the function in a subshell under set -e, its status the
# area's, and its result in failed and passed, which a later area of the same lane reads.
run_area() {
  local name="$1" rc
  shift
  ( set -e; cd "$root"; "$@" )
  rc=$?
  if [ "$rc" = 0 ]; then passed="$passed$name "; else failed=1; fi
  return "$rc"
}

# --- Before the lanes part --------------------------------------------------------------------
# What two areas would both do, done once, so that nothing is built twice at once into the same
# folder and no database is migrated by two at once: every frontend built, for web and e2e; every
# C# solution restored and built in Release, the libraries' for libs and each service's for its
# dotnet area and for e2e, which starts every service with `dotnet run -c Release`; and each
# service's migrations, for its area and for e2e. The areas then leave those steps out, and e2e
# starts the platform --built and --migrated.
reaches() { # <service name>: whether an area that runs needs its migrations
  local where
  [ "$(area e2e)" = true ] && return 0
  where="$(jq -r --arg n "$1" '.services[] | select(.name == $n) | .area' infra/services.json)"
  if [ "$where" = dotnet ]; then
    area dotnet_services | jq -e --arg n "$1" 'any(.[]; .name == $n)' > /dev/null
  else
    [ "$(area "$where")" = true ]
  fi
}
setup_area() {
  local dir name dirs
  if [ "$(area web)" = true ] || [ "$(area e2e)" = true ]; then build_frontends; fi
  dirs=""
  if [ "$(area libs)" = true ]; then
    for dir in libs/dotnet/*/; do ls "$dir"*.slnx > /dev/null 2>&1 && dirs="$dirs ${dir%/}"; done
  fi
  for name in $(bash scripts/dev/services.sh names); do
    if reaches "$name"; then
      dir="$(jq -r --arg n "$name" '.services[] | select(.name == $n and .language == "dotnet") | .dir' infra/services.json)"
      [ -z "$dir" ] || dirs="$dirs $dir"
    fi
  done
  for dir in $dirs; do
    (
      cd "$dir"
      if [ -f .config/dotnet-tools.json ]; then run dotnet tool restore; fi
      run dotnet restore --locked-mode
      run dotnet build --no-restore -c Release
    )
  done
  for name in $(bash scripts/dev/services.sh names); do
    if reaches "$name"; then run bash scripts/dev/services.sh run "$name" migrate; fi
  done
}

# --- The run ----------------------------------------------------------------------------------
pg_stop
free_ports || exit 1
write_infra_env || exit 1
echo "=== postgres"
pg_start || { echo "check: Postgres did not start"; exit 1; }

echo
echo "=== setup"
start="$(date +%s)"
lanes_peak_start "$logs/setup.peak"
run_area setup setup_area
rc=$?
took="$(( $(date +%s) - start ))s"
lanes_peak_stop "$logs/setup.peak"
took="$took$(lanes_peak_note "$logs/setup.peak")"
if [ "$rc" = 0 ]; then
  prepared=1
  summary="ok setup ($took)"$'\n'
else
  # Each area does its own steps again, as before the lanes, so a failure is told by the area it
  # breaks, and they run in turn, since two of them would build into the same folder at once.
  summary="FAIL setup ($took)"$'\n'
  lanes_turn=1
  echo "check: the setup failed, so every area does its own setup, and the lanes run in turn"
fi

# The lanes: the languages' tests in one, the scripts, the frontends and e2e in the other, both on
# the one Postgres, in turn unless LANES_AT_ONCE=1 asks and the worker has the memory; see
# scripts/dev/check-lanes.sh. When e2e runs, the core runs alone before them, in lane 0, since e2e
# runs `cargo run` in the same CARGO_TARGET_DIR the core's area compiles in, and beside it e2e's
# first tests failed.
core_lane=1
[ "$(area e2e)" = true ] && core_lane=0
[ "$(area core)" = true ] && lane_area "$core_lane" core run_area core core_area
for a in canary brain libs; do
  [ "$(area "$a")" = true ] && lane_area 1 "$a" run_area "$a" "${a}_area"
done
# Which of its tests each C# service runs, picked by scripts/ci/dotnet-tests.sh from the same paths:
# every test project whole when everything runs.
while IFS= read -r svc; do
  [ -n "$svc" ] || continue
  tests=all
  if [ "$all" = 0 ]; then
    tests="$(printf '%s\n' "$paths" | bash scripts/ci/dotnet-tests.sh pick --worker "$(jq -r .dir <<< "$svc")")" \
      || { echo "check: dotnet-tests.sh failed"; exit 1; }
  fi
  echo "check: dotnet-$(jq -r .name <<< "$svc") runs $tests"
  lane_area 1 "dotnet-$(jq -r .name <<< "$svc")" run_area "dotnet-$(jq -r .name <<< "$svc")" dotnet_area "$svc" "$tests"
done < <(area dotnet_services | jq -c '.[]')
for a in scripts web; do
  [ "$(area "$a")" = true ] && lane_area 2 "$a" run_area "$a" "${a}_area"
done
if [ "$(area e2e)" = true ]; then
  # Emptied once, here, so every picture in it is one this check took, whatever wrote it.
  lanes_pictures e2e/screenshots
  lane_area 2 e2e run_area e2e e2e_area "$scope"
fi
echo
# Not in a condition, where bash would ignore the set -e each area runs under.
lanes_run
[ "$?" = 0 ] || failed=1

# The start, .devflow/start.test.sh, as a copy of a feature runs it: it starts the platform itself,
# three times, on the ports e2e's own holds, so it runs after the lanes, alone, on a Postgres of its
# own, and whenever e2e runs its whole suite, so the start is tried whenever the whole platform is,
# a change under .devflow/ among them. It takes some minutes, the frontends built and every service
# migrated on each start.
start_summary=""
if [ "$(area e2e)" = true ] && [ "$scope" = all ]; then
  echo
  echo "=== start"
  start="$(date +%s)"
  pg_stop
  if bash .devflow/start.test.sh; then
    start_summary="ok start ($(( $(date +%s) - start ))s)"$'\n'
  else
    start_summary="FAIL start ($(( $(date +%s) - start ))s)"$'\n'
    failed=1
  fi
fi

echo
printf '%s%s%s' "$summary" "$lanes_summary" "$start_summary"
[ "$(area hosted)" = true ] && echo "skip hosted (it builds and runs the images; CI's hosted job runs infra/hosted/check.sh)"
if [ "$failed" = 0 ]; then
  echo "check: passed"
  exit 0
fi
echo "check: failed"
exit 1
