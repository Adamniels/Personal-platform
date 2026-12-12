#!/usr/bin/env bash
# Dev flow's check of a card: what CI's ci.yml runs for the change, in one worker, without
# containers. The steps of each area are those of its workflow under .github/workflows/, as
# scripts/dev/gate.sh runs them on the Mac mini, against a throwaway Postgres 18 started here, and
# e2e behind a Caddy started here at https://localhost:9443 rather than in compose at
# https://platform.test. hosted, which builds and runs the images, is not run: CI on GitHub runs it.
#
# What runs. With DEVFLOW_BASE_COMMIT, the paths the card changed since it are put to the
# project's own scoping, scripts/ci/changed-areas.sh, and e2e to scripts/dev/e2e-scope.sh, as
# gate.sh does. A path those rules set nothing for runs everything, unless it is one they leave
# out on purpose (Brain/docs/, design/reference/) or documentation nothing reads (docs/,
# High-level/, desk/); so does a file at the repository's top, anything under .devflow/ or
# .github/, and an empty diff. Without DEVFLOW_BASE_COMMIT, on the check of the recipe and a trial,
# everything runs. Every area runs even after one fails, as CI's jobs do.
#
#   bash .devflow/check.sh
#
# Exit codes: 0 every area passed, 1 one failed or the setup did.
set -uo pipefail

cd "$(dirname "$0")/.." || exit 1
. .devflow/lib.sh

logs="$(mktemp -d /tmp/devflow-check.XXXXXX)"
finish() {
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

# placed <path>: whether the project's scoping knows what the path reaches.
placed() {
  local out
  case "$1" in
    .devflow/* | .github/*) return 1 ;;
    */*) ;;
    *) return 1 ;;
  esac
  out="$(printf '%s\n' "$1" | bash scripts/ci/changed-areas.sh)" || return 1
  grep -q '=true$' <<< "$out" && return 0
  grep -q '^dotnet_services=\[\]$' <<< "$out" || return 0
  case "$1" in
    Brain/docs/* | design/reference/* | docs/* | High-level/* | desk/*) return 0 ;;
  esac
  return 1
}

if [ "$all" = 0 ]; then
  while IFS= read -r path; do
    [ -n "$path" ] || continue
    if ! placed "$path"; then
      echo "check: $path is not placed by changed-areas.sh, so everything runs"
      all=1
      break
    fi
  done <<< "$paths"
fi

if [ "$all" = 1 ]; then
  areas="$(bash scripts/ci/changed-areas.sh --all)" || { echo "check: changed-areas.sh failed"; exit 1; }
  scope=all
else
  areas="$(printf '%s\n' "$paths" | bash scripts/ci/changed-areas.sh)" || { echo "check: changed-areas.sh failed"; exit 1; }
  scope=""
  if grep -q '^e2e=true$' <<< "$areas"; then
    scope="$(printf '%s\n' "$paths" | bash scripts/dev/e2e-scope.sh | tr '\n' ' ' | sed 's/ $//')" \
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
  (cd "$root" && run bash scripts/dev/services.sh run core migrate)
  run cargo clippy --locked --all-targets -- -D warnings
  (export CORE_TEST_ADMIN_DATABASE_URL="$(admin_url)"; run cargo test --locked)
  (
    export CORE_OWNER_DATABASE_URL="postgres://core_owner:$(pw CORE_OWNER_PASSWORD)@127.0.0.1:5432/core"
    run cargo test --locked --test app_roles -- --ignored
  )
  # The version core.yml installs; the recipe's, unless the workflow has moved on.
  have="$(cargo sqlx --version 2> /dev/null | awk '{ print $NF }')" || have=""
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
  run bash scripts/dev/services.sh run brain migrate
  cd Brain
  run uv run ruff check
  run uv run ruff format --check
  run uv run mypy
  (export BRAIN_TEST_ADMIN_DATABASE_URL="$(admin_url)"; run uv run pytest)
}

libs_area() {
  local dir status=0 found=0
  for dir in libs/python/*/; do
    [ -f "$dir/pyproject.toml" ] || continue
    found=1
    # Chained with &&: set -e is ignored in a subshell on the left of ||, so it would let a
    # failing step through whenever the last one passed.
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
        { [ ! -f .config/dotnet-tools.json ] || run dotnet tool restore; } &&
        run dotnet restore --locked-mode &&
        run dotnet format --verify-no-changes --no-restore &&
        run dotnet build --no-restore -c Release &&
        run dotnet test --no-build --no-restore -c Release
    ) || status=1
  done
  [ "$found" = 1 ] || echo "no library under libs/, nothing to check"
  return "$status"
}

# dotnet_area <one object of changed-areas.sh's dotnet_services>, as dotnet.yml.
dotnet_area() {
  local json="$1" name dir app_var admin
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
  if [ -f .config/dotnet-tools.json ]; then run dotnet tool restore; fi
  run dotnet restore --locked-mode
  run dotnet format --verify-no-changes --no-restore
  run dotnet build --no-restore -c Release
  if [ "$(field postgres)" = true ]; then
    (cd "$root" && run bash scripts/dev/services.sh run "$name" migrate)
    export "$admin=$(admin_url)"
  fi
  run dotnet test --no-build --no-restore -c Release
}

# Test files known to race, run once more when they fail, so a failure that repeats still fails
# the area. gate.test.sh's --start-platform cases check its fakes' shared log while the services
# it started in the background may still be writing to it, so one of them fails about half the
# time on a Linux worker. Remove it here once the test waits for its background starts.
flaky_tests=" scripts/dev/gate.test.sh "

scripts_area() {
  local t status=0
  for t in $(find scripts -name '*.test.sh' | sort); do
    run bash "$t" && continue
    case "$flaky_tests" in
      *" $t "*)
        echo "== $t failed, and is known to race: running it once more"
        run bash "$t" || status=1
        ;;
      *) status=1 ;;
    esac
  done
  return "$status"
}

web_area() {
  local dir status=0
  for dir in $(bash scripts/ci/frontends.sh); do
    (
      cd "$dir" &&
        run npm ci &&
        run npx biome ci . &&
        run npx tsc --noEmit &&
        run npx vitest run &&
        run npm run build
    ) || { echo "FAILED $dir"; status=1; }
  done
  return "$status"
}

# e2e_area <scope>: e2e.yml against the platform started here, the files e2e-scope.sh picked, all,
# or none, when only the suite's lint runs, as gate.sh does.
e2e_area() {
  local origin=https://localhost:9443 built=""
  trap stop_started EXIT
  case "$passed" in *" web "*) built=--built ;; esac
  platform_up "$origin" "$origin" "$logs" $built
  cd e2e
  rm -f screenshots/*.png
  run uv run playwright install chromium
  case "$1" in
    all) run uv run pytest --base-url "$origin" ;;
    "") echo "== no e2e test reaches this change" ;;
    # shellcheck disable=SC2086
    *) run uv run pytest --base-url "$origin" $1 ;;
  esac
  run uv run ruff check
  run uv run ruff format --check
}

failed=0 passed=" " summary=""
# run_area <name> <function> [args...]: the function in a subshell under set -e.
run_area() {
  local name="$1" start rc
  shift
  start="$(date +%s)"
  echo
  echo "=== $name"
  ( set -e; cd "$root"; "$@" )
  rc=$?
  if [ "$rc" = 0 ]; then
    summary="${summary}ok $name ($(( $(date +%s) - start ))s)"$'\n'
    passed="$passed$name "
  else
    summary="${summary}FAIL $name ($(( $(date +%s) - start ))s)"$'\n'
    failed=1
  fi
}

# --- The run ----------------------------------------------------------------------------------
pg_stop
free_ports || exit 1
write_infra_env || exit 1
echo "=== postgres"
pg_start || { echo "check: Postgres did not start"; exit 1; }

for a in core canary brain libs; do
  [ "$(area "$a")" = true ] && run_area "$a" "${a}_area"
done
while IFS= read -r svc; do
  [ -n "$svc" ] || continue
  run_area "dotnet-$(jq -r .name <<< "$svc")" dotnet_area "$svc"
done < <(area dotnet_services | jq -c '.[]')
for a in scripts web; do
  [ "$(area "$a")" = true ] && run_area "$a" "${a}_area"
done
[ "$(area e2e)" = true ] && run_area e2e e2e_area "$scope"

echo
printf '%s' "$summary"
[ "$(area hosted)" = true ] && echo "skip hosted (it builds and runs the images; CI's hosted job runs infra/hosted/check.sh)"
if [ "$failed" = 0 ]; then
  echo "check: passed"
  exit 0
fi
echo "check: failed"
exit 1
