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
  (cd "$root" && run bash scripts/dev/services.sh run core migrate)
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
  run bash scripts/dev/services.sh run brain migrate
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
  if [ -f .config/dotnet-tools.json ]; then run dotnet tool restore; fi
  run dotnet restore --locked-mode
  run dotnet format --verify-no-changes --no-restore
  run dotnet build --no-restore -c Release
  if [ "$(field postgres)" = true ]; then
    (cd "$root" && run bash scripts/dev/services.sh run "$name" migrate)
    export "$admin=$(admin_url)"
  fi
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
  run_area "dotnet-$(jq -r .name <<< "$svc")" dotnet_area "$svc" "$tests"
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
