#!/usr/bin/env bash
# Checks that every step of the checks that loop over folders can fail them: the frontends' in
# web.yml, the libraries' in libs.yml, and both in .devflow/check.sh, which Dev flow runs on a
# card. Bash ignores `set -e` inside `( ... ) || ...`, even when the subshell sets it itself, so
# there only the last command decides and a failing lint, type check or test passes: the steps are
# joined with && instead. Each one's own code is cut out of its file and run in a throwaway
# folder, with fake npm, npx, uv and dotnet that fail one step at a time, so nothing is installed
# or built. scripts/dev/gate.sh, with the same loops, is held to it in gate.test.sh.
# Run: bash scripts/ci/failing-steps.test.sh
set -uo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
repo="$(cd "$here/../.." && pwd -P)"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT

pass=0 fail=0
check() { # name, condition result
  if [ "$2" = 0 ]; then pass=$((pass + 1)); echo "ok   $1"; else fail=$((fail + 1)); echo "FAIL $1"; fi
}

# The fakes: each logs its call and the folder it ran in, and fails when that line contains FAKE_FAIL.
mkdir -p "$tmp/bin"
cat > "$tmp/bin/fake" <<'FAKE'
#!/usr/bin/env bash
line="$(basename "$0") $* @ ${PWD##*/}"
echo "$line" >> "$FAKE_LOG"
[ -z "${FAKE_FAIL:-}" ] || [[ "$line" != *"$FAKE_FAIL"* ]]
FAKE
chmod +x "$tmp/bin/fake"
for t in npm npx uv dotnet; do ln -s "$tmp/bin/fake" "$tmp/bin/$t"; done
export PATH="$tmp/bin:$PATH" FAKE_LOG="$tmp/calls.log"

# Two folders of each kind, so a case can tell that the second still runs after the first failed.
mkdir -p "$tmp/w/scripts/ci" "$tmp/w/one" "$tmp/w/two"
printf 'echo one\necho two\n' > "$tmp/w/scripts/ci/frontends.sh"
for d in one two; do
  mkdir -p "$tmp/w/libs/python/$d" "$tmp/w/libs/dotnet/$d/.config"
  touch "$tmp/w/libs/python/$d/pyproject.toml" "$tmp/w/libs/dotnet/$d/$d.slnx" \
    "$tmp/w/libs/dotnet/$d/.config/dotnet-tools.json"
done

# workflow_step <workflow> <step name>: the step's `run: |` block, without its indentation.
workflow_step() {
  awk -v name="$2" '
    $0 ~ "^ *- name: " name "$" { found = 1; next }
    found && /^ *run: \|$/ { match($0, /^ */); indent = RLENGTH; inside = 1; next }
    inside && NF { match($0, /^ */); if (RLENGTH <= indent) exit; print substr($0, indent + 3) }
  ' "$repo/.github/workflows/$1.yml"
}
# devflow_area <area>: check.sh's own function for the area, run by its own run_area.
devflow_area() {
  echo 'set -uo pipefail; root="$PWD" failed=0 passed=" " summary=""'
  echo 'run() { "$@"; }'
  sed -n "/^$1_area() {/,/^}/p;/^run_area() {/,/^}/p" "$repo/.devflow/check.sh"
  echo "run_area $1 $1_area; exit \"\$failed\""
}
workflow_step web "Gate every frontend" > "$tmp/web.yml"
workflow_step libs "Lint, format, types and tests" > "$tmp/libs.yml-python"
workflow_step libs "Restore, format, build and tests" > "$tmp/libs.yml-dotnet"
devflow_area web > "$tmp/check.sh-web"
devflow_area libs > "$tmp/check.sh-libs"

# runs <file> [failing step]: the code as GitHub runs a step, under bash -e.
runs() { : > "$FAKE_LOG"; (cd "$tmp/w" && FAKE_FAIL="${2:-}" bash -e "$tmp/$1" > /dev/null 2>&1); }

# every_step <file> <step>...: passes with nothing failing, every step run in both folders; and
# fails when any one step fails in the first folder, the second still checked.
every_step() {
  local file="$1" step rc
  shift
  runs "$file"; rc=$?
  for step in "$@"; do
    grep -qF -- "$step @ one" "$FAKE_LOG" && grep -qF -- "$step @ two" "$FAKE_LOG" || rc=1
  done
  check "$file runs every step in every folder and passes" "$rc"
  for step in "$@"; do
    runs "$file" "$step @ one"; rc=$?
    check "$file fails when '$step' does, and still checks the next folder" \
      $([ "$rc" != 0 ] && grep -qF -- "$1 @ two" "$FAKE_LOG"; echo $?)
  done
}

web=("npm ci" "npx biome ci ." "npx tsc --noEmit" "npx vitest run" "npm run build")
python=("uv run ruff check" "uv run ruff format --check" "uv run mypy" "uv run pytest")
dotnet=("dotnet tool restore" "dotnet restore --locked-mode" "dotnet format --verify-no-changes --no-restore"
  "dotnet build --no-restore -c Release" "dotnet test --no-build --no-restore -c Release")
every_step web.yml "${web[@]}"
every_step libs.yml-python "${python[@]}"
every_step libs.yml-dotnet "${dotnet[@]}"
every_step check.sh-web "${web[@]}"
every_step check.sh-libs "${python[@]}" "${dotnet[@]}"

echo "$pass passed, $fail failed"
[ "$fail" = 0 ]
