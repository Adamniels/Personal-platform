#!/usr/bin/env bash
# Checks that CI tests the committed lockfiles: every cargo command in a workflow that resolves
# dependencies passes --locked, every job that runs `uv run` sets UV_LOCKED to 1, and npm installs
# only with `npm ci`, and every `dotnet restore` passes --locked-mode while `dotnet build` and
# `dotnet test` pass --no-restore, here and in scripts/ci/dotnet-tests.sh, which runs dotnet.yml's
# tests, so the one restore is the locked one. The commands in infra/services.json, which e2e.yml and the agents run through
# scripts/dev/services.sh, are held to the same: cargo with --locked, and `uv run` with
# UV_LOCKED=1 in front, since they also run outside any job's env. Without them cargo, uv and npm resolve again when a lockfile does not match
# its manifest, and the push goes green. Every Dockerfile in the repository is held to the rules
# infra/hosted/tests/agree.test.sh holds them to, through the same scripts/ci/dockerfile.sh, so
# the scripts job checks them on every pull request and not only when the hosted check runs.
# The same checks run on sample workflows, so they cannot pass by matching nothing.
# Run: bash scripts/ci/workflows-locked.test.sh
set -uo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
workflows="$here/../../.github/workflows"
manifest="$here/../../infra/services.json"
pass=0
fail=0

# cargo_unlocked <file>...: prints "checked <n>", then one line per cargo command that should pass
# --locked and does not. `cargo run`, `cargo test` and `cargo clippy` need it before the first
# `--`, since what follows goes to the binary or the test harness. `cargo sqlx prepare` has no
# such flag and passes what follows `--` to cargo, so there it goes after the `--`. A command ends
# at a shell separator or a redirection. Comment lines are skipped.
cargo_unlocked() {
  awk '
    function ends(t) { return t ~ /^(;|&&|\|\||\||&)$/ || t ~ /^[0-9]*[<>]/ }
    /^[ \t]*#/ { next }
    {
      n = split($0, t, /[ \t]+/)
      for (i = 1; i <= n; i++) {
        if (t[i] != "cargo") continue
        if (t[i + 1] ~ /^(run|test|clippy)$/) { sub_ = t[i + 1]; j = i + 2; after = 0 }
        else if (t[i + 1] == "sqlx" && t[i + 2] == "prepare") { sub_ = "sqlx prepare"; j = i + 3; after = 1 }
        else continue
        checked++
        seen = 0; locked = 0
        for (; j <= n && !ends(t[j]); j++) {
          if (t[j] == "--") { seen = 1; continue }
          if (t[j] == "--locked" && seen == after) locked = 1
        }
        if (!locked) printf "%s:%d: cargo %s without --locked %s the --: %s\n", FILENAME, FNR, sub_, (after ? "after" : "before"), $0
      }
    }
    END { printf "checked %d\n", checked }
  ' "$@"
}

# uv_unlocked <file>...: prints "checked <n>", the jobs that run `uv run`, then one line per such job
# whose own `env` does not set UV_LOCKED to 1. A step's env does not count, since it covers that
# step alone. Indentation is read, not assumed: a job is a key one level under `jobs:`, and its
# keys are the next level under it.
uv_unlocked() {
  awk '
    function indent(s) { match(s, /^ */); return RLENGTH }
    function flush() {
      if (job != "" && uses) {
        checked++
        if (!locked) printf "%s: job %s runs uv run without UV_LOCKED: \"1\" in its env\n", file, job
      }
      job = ""; uses = 0; locked = 0; key = -1; in_env = 0
    }
    FNR == 1 { flush(); in_jobs = 0; file = FILENAME }
    /^[ \t]*(#|$)/ { next }
    {
      d = indent($0)
      if (d == 0) { flush(); in_jobs = ($0 ~ /^jobs:/); job_d = -1; next }
      if (!in_jobs) next
      if (job_d < 0) job_d = d
      if (d == job_d) { flush(); job = $1; sub(/:$/, "", job); next }
      if (key < 0) key = d
      if (d == key) in_env = ($1 == "env:")
      else if (d > key && in_env && $0 ~ /^ *UV_LOCKED: *("1"|1) *(#.*)?$/) locked = 1
      if ($0 ~ /(^|[^A-Za-z0-9_-])uv run( |$)/) uses = 1
    }
    END { flush(); printf "checked %d\n", checked }
  ' "$@"
}

# npm_unlocked <file>...: prints one line per npm command that installs other than `npm ci`, then
# "checked <n>", the npm commands that install. `npm install` and its aliases resolve again when
# package-lock.json does not match package.json, where `npm ci` fails. Comment lines are skipped.
npm_unlocked() {
  awk '
    /^[ \t]*#/ { next }
    {
      n = split($0, t, /[ \t]+/)
      for (i = 1; i <= n; i++) {
        if (t[i] !~ /^\(?npm$/) continue
        c = t[i + 1]
        sub(/[;)&|]+$/, "", c)
        if (c == "ci") { checked++; continue }
        if (c ~ /^(install|i|in|add|update|up|upgrade)$/) {
          checked++
          printf "%s:%d: npm %s instead of npm ci: %s\n", FILENAME, FNR, c, $0
        }
      }
    }
    END { printf "checked %d\n", checked }
  ' "$@"
}

# dotnet_unlocked <file>...: prints one line per `dotnet restore` without --locked-mode and per
# `dotnet build` or `dotnet test` without --no-restore, then "checked <n>", the commands of the
# three. Without --locked-mode a restore rewrites a packages.lock.json that does not match the
# projects, and a build or test without --no-restore restores again, unlocked. A command ends at a
# shell separator or a redirection. Comment lines are skipped.
dotnet_unlocked() {
  awk '
    function ends(t) { return t ~ /^(;|&&|\|\||\||&)$/ || t ~ /^[0-9]*[<>]/ }
    /^[ \t]*#/ { next }
    {
      n = split($0, t, /[ \t]+/)
      for (i = 1; i <= n; i++) {
        if (t[i] !~ /^\(?dotnet$/) continue
        c = t[i + 1]
        if (c == "restore") want = "--locked-mode"
        else if (c == "build" || c == "test") want = "--no-restore"
        else continue
        checked++
        found = 0
        for (j = i + 2; j <= n && !ends(t[j]); j++) {
          w = t[j]; sub(/[;)&|]+$/, "", w)
          if (w == want) found = 1
          if (t[j] ~ /[;)&|]$/) break
        }
        if (!found) printf "%s:%d: dotnet %s without %s: %s\n", FILENAME, FNR, c, want, $0
      }
    }
    END { printf "checked %d\n", checked }
  ' "$@"
}

# commands_uv_unlocked <file>...: for a file of commands, one per line, prints one line per command
# running `uv run` without UV_LOCKED=1 set in front of it, then "checked <n>", the commands that run
# `uv run`.
commands_uv_unlocked() {
  awk '
    /(^|[^A-Za-z0-9_-])uv run( |$)/ {
      checked++
      if ($0 !~ /(^|[ \t])UV_LOCKED=1[ \t]+([A-Z_]+=[^ \t]*[ \t]+)*uv run( |$)/) printf "%s:%d: uv run without UV_LOCKED=1 in front: %s\n", FILENAME, FNR, $0
    }
    END { printf "checked %d\n", checked }
  ' "$@"
}

# check <name> <expected output, exact> <command...>
check() {
  local name="$1" want="$2" got
  shift 2
  got="$("$@" 2>&1)"
  if [ "$got" = "$want" ]; then
    echo "ok   $name"; pass=$((pass + 1))
  else
    echo "FAIL $name"; echo "     expected: $want"; echo "     got:      $got"; fail=$((fail + 1))
  fi
}

# The workflows as committed. The counts are what they hold today, so a cargo or uv step that
# moved out of reach of the check, by a rewrite it does not recognise, fails here too.
real=("$workflows"/*.yml)
check "cargo steps pass --locked" "checked 6" cargo_unlocked "${real[@]}"
check "uv jobs set UV_LOCKED" "checked 5" uv_unlocked "${real[@]}"
check "npm installs with npm ci" "checked 3" npm_unlocked "${real[@]}"
# dotnet.yml's restore and build in its parts and the restore and lint build of its format job, the
# same three with the tests in libs.yml's C# job, and the two tests scripts/ci/dotnet-tests.sh runs
# for dotnet.yml: the solution, and a project.
check "dotnet restores locked, and builds and tests without restoring" "checked 9" dotnet_unlocked "${real[@]}" "$here/dotnet-tests.sh"

tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT

# The manifest's commands as committed, one per line. The counts are what it holds today: the
# core's migrate and start, and the brain's migrate and both starts.
jq -r '.services[] | .migrate // empty, .start' "$manifest" > "$tmp/manifest.txt"
check "manifest cargo commands pass --locked" "checked 2" cargo_unlocked "$tmp/manifest.txt"
check "manifest uv commands set UV_LOCKED=1" "checked 3" commands_uv_unlocked "$tmp/manifest.txt"

# Every Dockerfile git tracks. The count is the installs they hold today, each a cargo build, a uv
# sync, an npm ci or a dotnet restore, so one moved out of reach of the check fails here too: the
# core's cargo build, canary's and the brain's uv sync, two npm ci each in the brain's, review's and
# Dev flow's images and one in the proxy's, review's dotnet restore and Dev flow's two, its service's
# and its machine program's, the MCP service's dotnet restore, and the notification service's two
# npm ci and its dotnet restore.
dockerfiles=()
while IFS= read -r f; do dockerfiles+=("$here/../../$f"); done < <(git -C "$here/../.." ls-files ':(glob)**/Dockerfile')
check "Dockerfiles install locked" "checked 17" bash "$here/dockerfile.sh" unlocked "${dockerfiles[@]}"

# Samples, so each check is seen to fail.

cat > "$tmp/Dockerfile" <<'EOF2'
FROM rust AS build
# RUN cargo build in a comment is not a command
RUN cargo build --release
RUN --mount=type=cache,target=/x \
    cargo build --release --locked && cp a b
RUN uv sync --no-dev
RUN npm install && npm ci
RUN dotnet restore --locked-mode && dotnet publish -c Release
EOF2
check "sample Dockerfile lines" "$tmp/Dockerfile: cargo build without --locked: RUN cargo build --release
$tmp/Dockerfile: uv sync without --locked: RUN uv sync --no-dev
$tmp/Dockerfile: npm installs other than npm ci: RUN npm install 
$tmp/Dockerfile: dotnet publish restores again without --no-restore:  dotnet publish -c Release
checked 5" bash "$here/dockerfile.sh" unlocked "$tmp/Dockerfile"

cat > "$tmp/cargo.yml" <<'EOF'
jobs:
  check:
    steps:
      # cargo test in a comment is not a command
      - run: cargo test
      - run: cargo test --locked --test app_roles -- --ignored
      - run: cargo run -- migrate --locked
      - run: nohup cargo run --locked -q > "$RUNNER_TEMP/core.log" 2>&1 &
      - run: cargo clippy --all-targets -- -D warnings
      - run: cargo sqlx prepare --check -- --all-targets --locked
      - run: cargo sqlx prepare --locked --check -- --all-targets
      - run: cargo fmt --check
      - run: cargo install sqlx-cli --locked
      - run: |
          cargo run --locked -q -- keygen >> .env
          cargo run -q -- keygen --locked >> .env
EOF
check "sample cargo lines" "$tmp/cargo.yml:5: cargo test without --locked before the --:       - run: cargo test
$tmp/cargo.yml:7: cargo run without --locked before the --:       - run: cargo run -- migrate --locked
$tmp/cargo.yml:9: cargo clippy without --locked before the --:       - run: cargo clippy --all-targets -- -D warnings
$tmp/cargo.yml:11: cargo sqlx prepare without --locked after the --:       - run: cargo sqlx prepare --locked --check -- --all-targets
$tmp/cargo.yml:16: cargo run without --locked before the --:           cargo run -q -- keygen --locked >> .env
checked 9" cargo_unlocked "$tmp/cargo.yml"

cat > "$tmp/uv.yml" <<'EOF'
name: Sample

env:
  UV_LOCKED: "1"

jobs:
  unlocked:
    runs-on: ubuntu-latest
    steps:
      - run: uv run pytest
  step_env_only:
    steps:
      - name: Lint
        env:
          UV_LOCKED: "1"
        run: uv run ruff check
  locked:
    env:
      OTHER: x
      UV_LOCKED: "1"
    steps:
      - run: nohup uv run uvicorn app:app &
  set_to_zero:
    env:
      UV_LOCKED: "0"
    steps:
      - run: |
          uv run pytest
  no_uv:
    steps:
      - run: uv sync --locked
EOF
check "sample uv jobs" "$tmp/uv.yml: job unlocked runs uv run without UV_LOCKED: \"1\" in its env
$tmp/uv.yml: job step_env_only runs uv run without UV_LOCKED: \"1\" in its env
$tmp/uv.yml: job set_to_zero runs uv run without UV_LOCKED: \"1\" in its env
checked 4" uv_unlocked "$tmp/uv.yml"

cat > "$tmp/npm.yml" <<'EOF'
jobs:
  check:
    steps:
      # npm install in a comment is not a command
      - run: npm ci
      - run: npm install
      - run: (cd design/ui && npm i)
      - run: npm run build
      - run: npx vitest run
EOF
cat > "$tmp/commands.txt" <<'EOF'
UV_LOCKED=1 uv run brain migrate
uv run uvicorn app:app
UV_LOCKED=0 uv run pytest
FOO=1 UV_LOCKED=1 BAR=2 uv run x
NOT_UV_LOCKED=1 uv run y
cargo run --locked -q
EOF
check "sample manifest uv commands" "$tmp/commands.txt:2: uv run without UV_LOCKED=1 in front: uv run uvicorn app:app
$tmp/commands.txt:3: uv run without UV_LOCKED=1 in front: UV_LOCKED=0 uv run pytest
$tmp/commands.txt:5: uv run without UV_LOCKED=1 in front: NOT_UV_LOCKED=1 uv run y
checked 5" commands_uv_unlocked "$tmp/commands.txt"

check "sample npm lines" "$tmp/npm.yml:6: npm install instead of npm ci:       - run: npm install
$tmp/npm.yml:7: npm i instead of npm ci:       - run: (cd design/ui && npm i)
checked 3" npm_unlocked "$tmp/npm.yml"

cat > "$tmp/dotnet.yml" <<'EOF'
jobs:
  check:
    steps:
      # dotnet restore in a comment is not a command
      - run: dotnet restore --locked-mode
      - run: dotnet restore
      - run: dotnet build --no-restore -c Release
      - run: dotnet build -c Release
      - run: dotnet test --no-build --no-restore -c Release
      - run: dotnet test --no-build -c Release
      - run: (cd x && dotnet restore --locked-mode && dotnet build -c Release)
      - run: dotnet restore > log --locked-mode
      - run: dotnet format --verify-no-changes --no-restore
      - run: dotnet tool restore
EOF
check "sample dotnet lines" "$tmp/dotnet.yml:6: dotnet restore without --locked-mode:       - run: dotnet restore
$tmp/dotnet.yml:8: dotnet build without --no-restore:       - run: dotnet build -c Release
$tmp/dotnet.yml:10: dotnet test without --no-restore:       - run: dotnet test --no-build -c Release
$tmp/dotnet.yml:11: dotnet build without --no-restore:       - run: (cd x && dotnet restore --locked-mode && dotnet build -c Release)
$tmp/dotnet.yml:12: dotnet restore without --locked-mode:       - run: dotnet restore > log --locked-mode
checked 9" dotnet_unlocked "$tmp/dotnet.yml"

# old_paths <root>: prints one line per tracked file and line under <root> that still names one of
# the platform's dev tools at its old place in the runner's folder, services.sh, gate.sh, e2e-scope.sh or
# reset-db.sh and their tests, by its path from the root or from a sibling folder (../agent/). They
# moved to scripts/dev/, where they outlive the runner. docs/superpowers/ and the recorded answers
# in contracts/github/ are history and keep the old paths.
old_paths() {
  git -C "$1" grep -nE '(scripts/|\.\./)agent/(services|gate|e2e-scope|reset-db)(\.test)?\.sh' \
    -- . ':(exclude)docs/superpowers' ':(exclude)contracts/github'
}

check "no_reference_to_the_old_paths" "" old_paths "$here/../.."

old="scripts/agent" rel="../agent"
mkdir -p "$tmp/refs/docs/superpowers/specs" "$tmp/refs/contracts/github" "$tmp/refs/scripts/ci" "$tmp/refs/infra"
git -C "$tmp/refs" init -q
printf 'bash %s/gate.sh\n' "$old" > "$tmp/refs/docs/superpowers/specs/x.md"
printf '{"body": "%s/services.sh"}\n' "$old" > "$tmp/refs/contracts/github/x.json"
printf 'bash "$here/%s/services.sh" areas\nbash scripts/dev/services.sh areas\n' "$rel" > "$tmp/refs/scripts/ci/x.sh"
printf 'bash %s/merge-gate.sh 1\nbash %s/reset-db.sh\nbash %s/e2e-scope.test.sh\n' "$old" "$old" "$old" > "$tmp/refs/infra/README.md"
git -C "$tmp/refs" add -A
check "sample references to the old paths" "infra/README.md:2:bash $old/reset-db.sh
infra/README.md:3:bash $old/e2e-scope.test.sh
scripts/ci/x.sh:1:bash \"\$here/$rel/services.sh\" areas" old_paths "$tmp/refs"

# runner_names <root>: prints one line per tracked file and line under <root> that still names the
# old runner, which Dev flow replaced: its scripts' folder, its two skills, the one that picks up a
# slice and the one that reviews a feature, or its reviewer agent. The patterns are built with a
# bracket, so this file does not name them itself. docs/superpowers/ and contracts/github/ are
# history and keep the names.
runner_names() {
  git -C "$1" grep -nE 'scripts/agen[t]/|pick-up-slic[e]|review-featur[e]|\.claude/agents/reviewe[r]\.md' \
    -- . ':(exclude)docs/superpowers' ':(exclude)contracts/github'
}

check "nothing_names_the_runner" "" runner_names "$here/../.."

skill="pick-up-$(printf slice)" review="review-$(printf feature)" agent=".claude/agents/$(printf reviewer).md"
mkdir -p "$tmp/runner/docs/superpowers" "$tmp/runner/contracts/github" "$tmp/runner/scripts/dev" "$tmp/runner/e2e" "$tmp/runner/.claude/skills/plan-feature"
git -C "$tmp/runner" init -q
printf 'bash %s/run.sh\n' "$old" > "$tmp/runner/docs/superpowers/x.md"
printf '{"body": "/%s"}\n' "$skill" > "$tmp/runner/contracts/github/x.json"
printf 'as /%s step 6\n' "$skill" > "$tmp/runner/.claude/skills/plan-feature/SKILL.md"
printf '# as %s/screenshots.sh prints them\n# run by the agents\n' "$old" > "$tmp/runner/scripts/dev/x.sh"
printf 'after %s\nthen /%s\nscripts/dev/gate.sh\n' "$agent" "$review" > "$tmp/runner/e2e/README.md"
git -C "$tmp/runner" add -A
check "sample names of the runner" ".claude/skills/plan-feature/SKILL.md:1:as /$skill step 6
e2e/README.md:1:after $agent
e2e/README.md:2:then /$review
scripts/dev/x.sh:1:# as $old/screenshots.sh prints them" runner_names "$tmp/runner"

# body_headings <skill>: prints the `## ` headings of the card body template in the plan-feature
# skill, the first ```markdown block under its step 4, in their order, then one line per line of
# the whole skill that names a `## Risk` heading. Dev flow reads a card's six headings and no Risk:
# a card marked for the owner carries the review label instead.
body_headings() {
  awk '
    /^## 4\./ { step = 1; next }
    step && /^## / { step = 0 }
    step && !done && /^```markdown/ { block = 1; next }
    block && /^```/ { block = 0; done = 1; next }
    block && /^## / { print }
  ' "$1"
  grep -n '## Risk' "$1" | sed 's/^/names: /'
}

plan_skill="$here/../../.claude/skills/plan-feature/SKILL.md"
check "plan_feature_writes_six_headings" "## Goal
## Context
## Acceptance
## Tasks
## Settled
## Out of scope" body_headings "$plan_skill"

# board_names <skill>: prints one line per line of the skill that names the old board, Project 5,
# its script or the proposer that read it, or a Ready status. Dev flow starts work from a label,
# so the skill sets no board field and no status.
board_names() {
  grep -nE 'Project 5|board\.sh|next\.sh|(^|[^A-Za-z])Ready([^A-Za-z]|$)' "$1"
}

check "plan_feature_names_no_board" "" board_names "$plan_skill"

mkdir -p "$tmp/skill"
cat > "$tmp/skill/SKILL.md" <<'EOF'
## 3. Cut
```markdown
## Not this one
```
## 4. The card body
Set it Ready with board.sh, on Project 5.
```markdown
## Goal
## Risk
```
```markdown
## Later block
```
## 5. Write it
## Risk is gone. Already read.
EOF
check "sample card body template" "## Goal
## Risk
names: 9:## Risk
names: 15:## Risk is gone. Already read." body_headings "$tmp/skill/SKILL.md"
check "sample board names" "6:Set it Ready with board.sh, on Project 5." board_names "$tmp/skill/SKILL.md"

# docs_naming_the_runner <root>: prints one line per tracked Markdown file and line under <root>
# that still says the platform is built the old way: the runner's loop script, its merge gate, the
# status it set for an approve, its skill that picked up a slice, its label for a pull request
# waiting for the owner to merge, or the GitHub Project it moved slices on, by its number.
# Dev flow builds, reviews and merges now, see High-level/docs/agent-workflow.md. A run.sh in a
# folder of its own, such as e2e/run.sh, is not the runner's. docs/superpowers/ is history, and so
# is contracts/README.md, which describes the recordings in contracts/github/.
# The patterns are built with a bracket, so this file does not name them itself.
docs_naming_the_runner() {
  git -C "$1" grep -nE '(^|[^[:alnum:]_./-]|scripts/agen[t]/)run\.s[h]|[Mm]erge[ -]gat[e]|review-o[k]|pick-up-slic[e]|owner-merg[e]|Project [5]' \
    -- '*.md' ':(exclude)docs/superpowers' ':(exclude)contracts/README.md'
}

check "docs_name_no_runner" "" docs_naming_the_runner "$here/../.."

gate="merge $(printf gate)" status="review-$(printf ok)" label="owner-$(printf merge)" board="Project $(printf 5)"
mkdir -p "$tmp/docs/docs/superpowers" "$tmp/docs/contracts" "$tmp/docs/e2e" "$tmp/docs/High-level/docs" "$tmp/docs/web"
git -C "$tmp/docs" init -q
printf 'bash %s/run.sh\nthe %s\n' "$old" "$gate" > "$tmp/docs/docs/superpowers/x.md"
printf 'the marker the %s reads\n' "$gate" > "$tmp/docs/contracts/README.md"
printf 'bash e2e/run.sh\nbash run.sh\n' > "$tmp/docs/e2e/README.md"
printf 'the %s\nMerge-%s\n%s is set\n/%s\nlabelled %s\non %s\n%s/run.sh\nthe gate\n' \
  "$gate" "$(printf gate)" "$status" "$skill" "$label" "$board" "$old" > "$tmp/docs/High-level/docs/x.md"
printf '// the %s and %s\n' "$gate" "$status" > "$tmp/docs/web/x.ts"
git -C "$tmp/docs" add -A
check "sample docs naming the runner" "High-level/docs/x.md:1:the $gate
High-level/docs/x.md:2:Merge-gate
High-level/docs/x.md:3:$status is set
High-level/docs/x.md:4:/$skill
High-level/docs/x.md:5:labelled $label
High-level/docs/x.md:6:on $board
High-level/docs/x.md:7:$old/run.sh
e2e/README.md:2:bash run.sh" docs_naming_the_runner "$tmp/docs"

# broken_links <root> <doc>...: prints one line per link in each doc, a path from <root>, that
# points at no file: a Markdown link, [text](target), whose target is not a web address or an
# anchor alone, and a Markdown file in backticks written as a path from a folder that exists at the
# top or beside the doc, such as `High-level/docs/how-we-build.md`, or `docs/devflow-architecture.md`
# in devflow/. A target is looked for beside the doc, then from the top, with any #anchor left off.
# A bare name, `how-we-build.md`, is left alone, since the docs write one for a document they have
# already placed, and so is a path in a folder of neither, such as a brief's `review/card.md`.
broken_links() {
  local root="$1" doc dir n kind target path first
  shift
  for doc in "$@"; do
    dir="$(dirname "$doc")"
    {
      grep -noE '\]\([^)[:space:]]+\)' "$root/$doc" | sed -E 's/^([0-9]+):\]\((.*)\)$/\1 link \2/'
      grep -noE '`[^`[:space:]]+/[^`[:space:]]*\.md(#[^`[:space:]]*)?`' "$root/$doc" | sed -E 's/^([0-9]+):`(.*)`$/\1 code \2/'
    } | sort -n -s -k1,1 | while read -r n kind target; do
      case "$target" in http://*|https://*|mailto:*|'#'*) continue ;; esac
      path="${target%%#*}"
      if [ "$kind" = code ]; then
        case "$path" in /*|'~'*|*[\*\<\>\{\}\$]*) continue ;; esac
        first="${path%%/*}"
        [ -e "$root/$first" ] || [ -e "$root/$dir/$first" ] || continue
      fi
      [ -e "$root/$dir/$path" ] || [ -e "$root/$path" ] || echo "$doc:$n: $target"
    done
  done
}

# The docs that say how the platform is built, which "The docs say how the platform is built now"
# (#566) changed. CLAUDE.md is a link to AGENTS.md.
check "the_changed_docs_link_to_files_that_exist" "" broken_links "$here/../.." \
  AGENTS.md High-level/docs/agent-workflow.md High-level/docs/how-we-build.md \
  High-level/docs/platform-architecture.md docs/README.md e2e/README.md infra/README.md \
  devflow/README.md devflow/docs/devflow-architecture.md

mkdir -p "$tmp/links/High-level/docs" "$tmp/links/devflow/docs"
touch "$tmp/links/High-level/docs/how-we-build.md" "$tmp/links/devflow/docs/devflow-architecture.md"
cat > "$tmp/links/devflow/README.md" <<'EOF'
[ok](docs/devflow-architecture.md) and [gone](docs/gone.md#part)
[web](https://example.com/x.md) [anchor](#settings)
`docs/devflow-architecture.md`, `High-level/docs/how-we-build.md#cards`, `High-level/docs/old.md`
`how-we-build.md`, `Briefs/reviewer.md`, `<n>/x.md`, `devflow/docs/missing.md`
EOF
check "sample links" "devflow/README.md:1: docs/gone.md#part
devflow/README.md:3: High-level/docs/old.md
devflow/README.md:4: devflow/docs/missing.md" broken_links "$tmp/links" devflow/README.md

# pg_disk <file>...: prints, per file and step in order, each Postgres setting the step turns off
# with ALTER SYSTEM, its reload, the host it reaches through PGHOST and its condition, and the
# name of a step that runs `dotnet test`, itself or through scripts/ci/dotnet-tests.sh. dotnet.yml's
# own throwaway Postgres, the service container on 127.0.0.1, is to stop waiting for the disk as a
# worker's does, before the tests, and only when the service has one. Comment lines are skipped.
pg_disk() {
  awk '
    function base(f) { sub(/.*\//, "", f); return f }
    FNR == 1 { step = ""; cond = ""; host = "" }
    /^[ \t]*#/ { next }
    /^ *- name: / { step = $0; sub(/^ *- name: */, "", step); cond = ""; host = "" }
    /^ *if: / && step != "" { cond = $0; sub(/^ *if: */, "", cond) }
    /^ *PGHOST: / && step != "" { host = $0; sub(/^ *PGHOST: */, "", host) }
    match($0, /ALTER SYSTEM SET [a-z_]+ *= *off/) {
      s = substr($0, RSTART + 17, RLENGTH - 17); sub(/ *=.*/, "", s)
      printf "%s: %s: %s off, on %s if %s\n", base(FILENAME), step, s, host, cond
    }
    /pg_reload_conf\(\)/ { printf "%s: %s: reload\n", base(FILENAME), step }
    /dotnet test|dotnet-tests\.sh" run/ { printf "%s: %s: dotnet test\n", base(FILENAME), step }
  ' "$@"
}

check "CI's test Postgres does not wait for the disk" "dotnet.yml: Create the database and roles: fsync off, on 127.0.0.1 if inputs.postgres
dotnet.yml: Create the database and roles: synchronous_commit off, on 127.0.0.1 if inputs.postgres
dotnet.yml: Create the database and roles: full_page_writes off, on 127.0.0.1 if inputs.postgres
dotnet.yml: Create the database and roles: reload
dotnet.yml: Test: dotnet test" pg_disk "$workflows/dotnet.yml"
# And no other workflow's Postgres is given them, such as e2e.yml's or the hosted check's.
check "no other workflow turns Postgres's disk off" "" bash -c 'grep -l "ALTER SYSTEM" "$@" | grep -v "/dotnet\.yml$"' _ "${real[@]}"

cat > "$tmp/pg.yml" <<'EOF'
jobs:
  check:
    steps:
      - name: Test
        run: dotnet test --no-build --no-restore
      - name: Too late
        if: inputs.postgres
        env:
          PGHOST: db.example
        run: |
          # ALTER SYSTEM SET fsync = off; in a comment is not a command
          psql <<'SQL'
          ALTER SYSTEM SET fsync = off;
          ALTER SYSTEM SET synchronous_commit = on;
          SQL
EOF
check "sample Postgres settings" "pg.yml: Test: dotnet test
pg.yml: Too late: fsync off, on db.example if inputs.postgres" pg_disk "$tmp/pg.yml"

echo "$pass passed, $fail failed"
[ "$fail" -eq 0 ]
