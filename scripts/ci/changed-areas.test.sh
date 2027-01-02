#!/usr/bin/env bash
# Offline tests for changed-areas.sh: paths in on stdin, seven area lines, dotnet_services and hosted
# out.
# Run: bash scripts/ci/changed-areas.test.sh
set -uo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
pass=0
fail=0

# check <name> <expected: "core canary brain libs scripts web e2e" as true/false words> <paths, newline separated>
# Compares the seven area lines; dotnet_services and hosted have checks of their own below.
check() {
  local name="$1" expected="$2" paths="$3" got
  got="$(printf '%s' "$paths" | bash "$here/changed-areas.sh" | grep -Ev '^(dotnet_services|hosted)=' | tr '\n' ' ' | sed 's/ $//')"
  if [ "$got" = "$expected" ]; then
    echo "ok   $name"; pass=$((pass + 1))
  else
    echo "FAIL $name"; echo "     expected: $expected"; echo "     got:      $got"; fail=$((fail + 1))
  fi
}

check "core source" "core=true canary=false brain=false libs=false scripts=false web=false e2e=true" "Core/src/lib.rs"
check "docs alone" "core=false canary=false brain=false libs=false scripts=false web=false e2e=false" "docs/README.md"
check "postgres init" "core=true canary=false brain=true libs=false scripts=false web=false e2e=true" "infra/postgres/initdb/core.sh"
check "brain postgres init" "core=true canary=false brain=true libs=false scripts=false web=false e2e=true" "infra/postgres/initdb/brain.sh"
check "other infra only e2e" "core=false canary=false brain=false libs=false scripts=false web=false e2e=true" "infra/compose.yaml"
check "canary source" "core=false canary=true brain=false libs=false scripts=false web=false e2e=true" "canary/app/main.py"
check "scripts" "core=false canary=false brain=false libs=false scripts=true web=false e2e=false" "scripts/ci/ci-ok.sh"
check "claude settings" "core=false canary=false brain=false libs=false scripts=true web=false e2e=false" ".claude/settings.json"
check "e2e dir" "core=false canary=false brain=false libs=false scripts=false web=false e2e=true" "e2e/run.sh"
check "contract fixture" "core=true canary=true brain=true libs=true scripts=false web=false e2e=true" "contracts/token/token.jwt"
check "a workflow sets its own area and scripts" "core=true canary=false brain=false libs=false scripts=true web=false e2e=false" ".github/workflows/core.yml"
check "brain source" "core=false canary=false brain=true libs=false scripts=false web=false e2e=true" "Brain/src/brain/app.py"
check "brain lockfile" "core=false canary=false brain=true libs=false scripts=false web=false e2e=true" "Brain/uv.lock"
check "brain docs alone" "core=false canary=false brain=false libs=false scripts=false web=false e2e=false" "Brain/docs/data-model.md"
check "brain readme" "core=false canary=false brain=true libs=false scripts=false web=false e2e=true" "Brain/README.md"
check "brain schema" "core=false canary=false brain=true libs=false scripts=false web=true e2e=true" "contracts/brain/openapi.json"
check "python library" "core=false canary=true brain=true libs=true scripts=false web=false e2e=true" "libs/python/platform-auth/pyproject.toml"
check "any library" "core=false canary=true brain=true libs=true scripts=false web=false e2e=true" "libs/README.md"
check "lowercase brain is not the brain, and no rule names it" "core=true canary=true brain=true libs=true scripts=true web=true e2e=true" "brain/app.py"
check "a new workflow sets all" "core=true canary=true brain=true libs=true scripts=true web=true e2e=true" ".github/workflows/new.yml"
check "mixed paths" "core=true canary=false brain=false libs=false scripts=true web=false e2e=true" "docs/a.md
Core/Cargo.toml
scripts/x.sh"
check "design package" "core=false canary=false brain=false libs=false scripts=false web=true e2e=true" "design/ui/src/button/button.tsx"
check "design values" "core=false canary=false brain=false libs=false scripts=false web=true e2e=true" "design/tokens.css"
check "design reference alone" "core=false canary=false brain=false libs=false scripts=false web=false e2e=false" "design/reference/home-desktop-light.png"
check "core frontend" "core=true canary=false brain=false libs=false scripts=false web=true e2e=true" "Core/web/src/main.tsx"
check "canary frontend" "core=false canary=true brain=false libs=false scripts=false web=true e2e=true" "canary/web/package.json"
check "brain frontend" "core=false canary=false brain=true libs=false scripts=false web=true e2e=true" "Brain/web/src/main.tsx"
check "frontend of a service without an area" "core=false canary=false brain=false libs=false scripts=false web=true e2e=true" "desk/web/src/app.tsx"
check "web deeper is not a frontend" "core=false canary=true brain=false libs=false scripts=false web=false e2e=true" "canary/app/web/x.py"
check "empty input" "core=false canary=false brain=false libs=false scripts=false web=false e2e=false" ""

# The service manifest.
check "the service manifest sets all" "core=true canary=true brain=true libs=true scripts=true web=true e2e=true" "infra/services.json"
check "a core path, from the manifest" "core=true canary=false brain=false libs=false scripts=false web=false e2e=true" "Core/x"
check "a canary path, from the manifest" "core=false canary=true brain=false libs=false scripts=false web=false e2e=true" "canary/x"
check "a brain path, from the manifest" "core=false canary=false brain=true libs=false scripts=false web=false e2e=true" "Brain/x"
check "brain docs still set nothing" "core=false canary=false brain=false libs=false scripts=false web=false e2e=false" "Brain/docs/x"
check "a folder whose name starts like a service's is not it, and no rule names it" "core=true canary=true brain=true libs=true scripts=true web=true e2e=true" "Corefoo/x"

# The folders and areas are read from the manifest: a fake repository holding a copy of the script
# and services.sh, with a manifest of its own.
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
mkdir -p "$tmp/scripts/ci" "$tmp/scripts/dev" "$tmp/infra"
cp "$here/changed-areas.sh" "$tmp/scripts/ci/"
cp "$here/../dev/services.sh" "$tmp/scripts/dev/"
cat > "$tmp/infra/services.json" <<'EOF'
{"services": [
  {"name": "review", "dir": "Review", "port": 1, "language": "dotnet", "area": "canary", "start": "true"},
  {"name": "core", "dir": "Services/core", "port": 2, "language": "rust", "area": "core", "start": "true"}
]}
EOF
fake() {
  local name="$1" expected="$2" paths="$3" got
  got="$(printf '%s' "$paths" | bash "$tmp/scripts/ci/changed-areas.sh" 2>/dev/null | grep -Ev '^(dotnet_services|hosted)=' | tr '\n' ' ' | sed 's/ $//')"
  if [ "$got" = "$expected" ]; then
    echo "ok   $name"; pass=$((pass + 1))
  else
    echo "FAIL $name"; echo "     expected: $expected"; echo "     got:      $got"; fail=$((fail + 1))
  fi
}
fake "a manifest's folder sets its area" "core=false canary=true brain=false libs=false scripts=false web=false e2e=true" "Review/src/x.cs"
fake "a nested folder sets its area" "core=true canary=false brain=false libs=false scripts=false web=false e2e=true" "Services/core/x"
fake "a folder not in the manifest is named by no rule" "core=true canary=true brain=true libs=true scripts=true web=true e2e=true" "Core/x"

# C# services. dotnet_services is one compact JSON array of the C# services to check, each the
# fields dotnet.yml takes; the checks compare the names in it, in manifest order, and one object
# whole.
names() { # names <changed-areas.sh> <args...>: the names in dotnet_services, space separated
  local script="$1" out json
  shift
  out="$(bash "$script" "$@" 2>&1)" || { echo "exit $?: $out"; return; }
  json="$(printf '%s\n' "$out" | sed -n 's/^dotnet_services=//p')"
  [ -n "$json" ] || { echo "no dotnet_services line"; return; }
  printf '%s' "$json" | jq -r 'map(.name) | join(" ")' 2>/dev/null || echo "not JSON: $json"
}
dotnet() { # dotnet <name> <expected names> <changed-areas.sh> <paths> [args...]
  local name="$1" expected="$2" script="$3" paths="$4" got
  shift 4
  got="$(printf '%s' "$paths" | names "$script" "$@")"
  if [ "$got" = "$expected" ]; then
    echo "ok   $name"; pass=$((pass + 1))
  else
    echo "FAIL $name"; echo "     expected: $expected"; echo "     got:      $got"; fail=$((fail + 1))
  fi
}

real="$here/changed-areas.sh"
dotnet "the C# library sets the manifest's C# services" "review devflow agents notifications" "$real" "libs/dotnet/PlatformAuth/x"
line="$(printf 'docs/README.md' | bash "$real" | grep '^dotnet_services=')"
if [ "$line" = "dotnet_services=[]" ]; then
  echo "ok   the empty list is written []"; pass=$((pass + 1))
else
  echo "FAIL the empty list is written []"; echo "     got: $line"; fail=$((fail + 1))
fi
check "a C# library sets libs and e2e, not canary or brain" "core=false canary=false brain=false libs=true scripts=false web=false e2e=true" "libs/dotnet/PlatformAuth/src/PlatformAuth/TokenVerifier.cs"
check "a Python library keeps setting libs, canary, brain and e2e" "core=false canary=true brain=true libs=true scripts=false web=false e2e=true" "libs/python/platform-auth/src/platform_auth/verify.py"

cat > "$tmp/infra/services.json" <<'EOF'
{"services": [
  {"name": "core", "dir": "Core", "port": 2, "language": "rust", "area": "core", "start": "true"},
  {"name": "review", "dir": "Review", "port": 3, "language": "dotnet", "area": "dotnet",
   "migrate": "dotnet run --no-restore -- migrate", "start": "dotnet run --no-restore",
   "ci": {"init_script": "infra/postgres/initdb/review.sh"},
   "database": {"name": "review", "owner": "review_owner", "app": "review_app",
     "owner_password": "REVIEW_OWNER_PASSWORD", "app_password": "REVIEW_APP_PASSWORD",
     "owner_url": "REVIEW_OWNER_DATABASE_URL", "app_url": "REVIEW_APP_DATABASE_URL"}},
  {"name": "notes", "dir": "Services/notes", "port": 4, "language": "dotnet", "area": "dotnet", "start": "true"}
]}
EOF
fakescript="$tmp/scripts/ci/changed-areas.sh"
dotnet "a C# library sets every C# service" "review notes" "$fakescript" "libs/dotnet/PlatformAuth/x"
fake "a C# library sets libs and e2e, not canary or brain, beside C# services" "core=false canary=false brain=false libs=true scripts=false web=false e2e=true" "libs/dotnet/PlatformAuth/x"
dotnet "a Python library sets no C# service" "" "$fakescript" "libs/python/platform-auth/x"
fake "a Python library keeps its areas beside C# services" "core=false canary=true brain=true libs=true scripts=false web=false e2e=true" "libs/python/platform-auth/x"
dotnet "a contract fixture sets every C# service" "review notes" "$fakescript" "contracts/token/token.jwt"
dotnet "a C# service's folder sets that service alone" "review" "$fakescript" "Review/src/Program.cs"
dotnet "a nested C# service's folder sets it" "notes" "$fakescript" "Services/notes/x.cs"
fake "a C# service's folder sets e2e and no other area" "core=false canary=false brain=false libs=false scripts=false web=false e2e=true" "Review/src/Program.cs"
dotnet "the manifest sets every C# service" "review notes" "$fakescript" "infra/services.json"
dotnet "a database script sets every C# service" "review notes" "$fakescript" "infra/postgres/initdb/review.sh"
dotnet "a workflow sets every C# service" "review notes" "$fakescript" ".github/workflows/dotnet.yml"
dotnet "docs set no C# service" "" "$fakescript" "docs/README.md"
dotnet "a folder whose name starts like a C# service's is not it, and no rule names it" "review notes" "$fakescript" "Reviewer/x"
dotnet "--all sets every C# service" "review notes" "$fakescript" "" --all
said="$(printf -- "--all" | bash "$fakescript" 2>&1 >/dev/null)"
if [ "$said" = "changed-areas: no rule names --all, so everything runs" ]; then
  echo "ok   --all is read as an argument, not a path"; pass=$((pass + 1))
else
  echo "FAIL --all is read as an argument, not a path"; echo "     said: $said"; fail=$((fail + 1))
fi
all="$(bash "$fakescript" --all < /dev/null | grep -Ev '^(dotnet_services|hosted)=' | tr '\n' ' ' | sed 's/ $//')"
if [ "$all" = "core=true canary=true brain=true libs=true scripts=true web=true e2e=true" ]; then
  echo "ok   --all sets every area"; pass=$((pass + 1))
else
  echo "FAIL --all sets every area"; echo "     got: $all"; fail=$((fail + 1))
fi
want='{"name":"review","dir":"Review","postgres":true,"init_script":"infra/postgres/initdb/review.sh","migrate":"dotnet run --no-restore -- migrate","database":"review","owner":"review_owner","app":"review_app","owner_url":"REVIEW_OWNER_DATABASE_URL","app_url":"REVIEW_APP_DATABASE_URL","owner_password":"REVIEW_OWNER_PASSWORD","app_password":"REVIEW_APP_PASSWORD"}
{"name":"notes","dir":"Services/notes","postgres":false,"init_script":"","migrate":"","database":"","owner":"","app":"","owner_url":"","app_url":"","owner_password":"","app_password":""}'
got="$(printf 'contracts/x' | bash "$fakescript" | sed -n 's/^dotnet_services=//p' | jq -c '.[]' 2>&1)"
if [ "$got" = "$want" ]; then
  echo "ok   each C# service is the fields dotnet.yml takes"; pass=$((pass + 1))
else
  echo "FAIL each C# service is the fields dotnet.yml takes"; echo "     expected: $want"; echo "     got:      $got"; fail=$((fail + 1))
fi
compact="$(printf 'contracts/x' | bash "$fakescript" | grep -c '^dotnet_services=\[.*\]$')"
if [ "$compact" = 1 ]; then
  echo "ok   dotnet_services is one line"; pass=$((pass + 1))
else
  echo "FAIL dotnet_services is one line"; fail=$((fail + 1))
fi

echo 'not json' > "$tmp/infra/services.json"
printf 'Core/x' | bash "$tmp/scripts/ci/changed-areas.sh" > "$tmp/out" 2>&1
rc=$?
if [ "$rc" -ne 0 ] && ! grep -q '=' "$tmp/out"; then
  echo "ok   fails, printing no area, when the manifest cannot be read"; pass=$((pass + 1))
else
  echo "FAIL fails, printing no area, when the manifest cannot be read"; echo "     rc=$rc: $(cat "$tmp/out")"; fail=$((fail + 1))
fi

# hosted: whether a change reaches what the hosted images are built from, so CI runs
# infra/hosted/check.sh. Source code alone does not; a dependency manifest, lockfile or toolchain pin
# anywhere does.
hosted() { # hosted <name> <true|false> <paths> [args...]
  local name="$1" expected="$2" paths="$3" got
  shift 3
  got="$(printf '%s' "$paths" | bash "$real" "$@" 2>&1 | sed -n 's/^hosted=//p')"
  if [ "$got" = "$expected" ]; then
    echo "ok   $name"; pass=$((pass + 1))
  else
    echo "FAIL $name"; echo "     expected: hosted=$expected"; echo "     got:      hosted=$got"; fail=$((fail + 1))
  fi
}
for path in infra/hosted/x scripts/deploy/x Core/Dockerfile .dockerignore infra/services.json \
  infra/postgres/initdb/x.sh Core/Cargo.lock Core/Cargo.toml Core/rust-toolchain.toml Brain/uv.lock \
  canary/pyproject.toml Brain/web/package-lock.json design/ui/package.json \
  review/src/Review/packages.lock.json review/Directory.Packages.props review/global.json \
  review/src/Review/Review.csproj .github/workflows/ci.yml .github/workflows/new.yml \
  Brain/.python-version Core/web/.node-version review/Directory.Build.props \
  infra/hosted/backup/Dockerfile libs/python/platform-auth/pyproject.toml; do
  hosted "$path sets hosted" true "$path"
done
for path in Core/src/x.rs Brain/src/brain/x.py review/src/Review/X.cs Brain/web/src/x.tsx \
  e2e/tests/x.py docs/README.md infra/README.md infra/compose.yaml infra/Caddyfile \
  scripts/ci/x.sh Core/Dockerfile.md Core/src/Dockerfile.rs; do
  hosted "$path does not set hosted" false "$path"
done
hosted "a hosted path among others sets hosted" true "Core/src/x.rs
docs/a.md
Brain/uv.lock"
hosted "no paths leave hosted false" false ""
hosted "--all sets hosted" true "" --all
count="$(printf 'Core/src/x.rs' | bash "$real" | grep -c '^hosted=')"
if [ "$count" = 1 ]; then
  echo "ok   hosted is one line"; pass=$((pass + 1))
else
  echo "FAIL hosted is one line"; echo "     got: $count"; fail=$((fail + 1))
fi


# --- What a change reaches, whole: the seven areas, the C# services by name and hosted --------------
# summary <paths> [args...]: the output as one line, dotnet_services as its names, "-" for none.
summary() {
  local out
  out="$(printf '%s' "$1" | bash "$real" "${@:2}" 2>/dev/null)" || { echo "exit $?"; return; }
  printf '%s\n' "$out" | while IFS='=' read -r k v; do
    if [ "$k" = dotnet_services ]; then
      v="$(printf '%s' "$v" | jq -r 'map(.name) | join(",")')"
      printf 'dotnet=%s ' "${v:--}"
    else
      printf '%s=%s ' "$k" "$v"
    fi
  done | sed 's/ $//'
}
# reach <name> <expected summary> <paths> [args...]
reach() {
  local name="$1" expected="$2" got
  got="$(summary "${@:3}")"
  if [ "$got" = "$expected" ]; then
    echo "ok   $name"; pass=$((pass + 1))
  else
    echo "FAIL $name"; echo "     expected: $expected"; echo "     got:      $got"; fail=$((fail + 1))
  fi
}
# areas <names...>: the summary that sets those, of core canary brain libs scripts web e2e hosted
# and dotnet=<list>.
areas() {
  local a out="" d=-
  for a in "$@"; do case "$a" in dotnet=*) d="${a#dotnet=}" ;; esac; done
  for a in core canary brain libs scripts web e2e; do
    case " $* " in *" $a "*) out="$out$a=true " ;; *) out="$out$a=false " ;; esac
  done
  out="${out}dotnet=$d "
  case " $* " in *" hosted "*) out="${out}hosted=true" ;; *) out="${out}hosted=false" ;; esac
  printf '%s' "$out"
}
everything="$(areas core canary brain libs scripts web e2e hosted dotnet=review,devflow,agents,notifications)"
nothing="$(areas)"

# docs run nothing
bad=""
for path in docs/README.md High-level/docs/how-we-build.md desk/docs/x.md Core/docs/core-architecture.md \
  Brain/docs/data-model.md canary/docs/x.md review/docs/x.md devflow/docs/devflow-architecture.md \
  devflow/README.md review/README.md notifications/README.md e2e/README.md contracts/README.md infra/README.md \
  infra/hosted/README.md libs/dotnet/README.md demo/README.md; do
  got="$(summary "$path")"
  [ "$got" = "$nothing" ] || bad="$bad"$'\n'"     $path: $got"
done
if [ -z "$bad" ]; then
  echo "ok   docs run nothing"; pass=$((pass + 1))
else
  echo "FAIL docs run nothing$bad"; fail=$((fail + 1))
fi
reach "the README a pyproject.toml reads runs as its folder: canary" "$(areas canary e2e)" "canary/README.md"
reach "the README a pyproject.toml reads runs as its folder: the brain" "$(areas brain e2e)" "Brain/README.md"
reach "the README a pyproject.toml reads runs as its folder: the Python library" "$(areas libs canary brain e2e)" \
  "libs/python/platform-auth/README.md"

# a C# service's page leaves its service out
reach "a C# service's page leaves its service out: Dev flow" "$(areas web e2e)" "devflow/web/src/sections.ts"
reach "a C# service's page leaves its service out: Review" "$(areas web e2e)" "review/web/src/main.tsx"
reach "a C# service's page's lockfile also reaches hosted" "$(areas web e2e hosted)" "devflow/web/package-lock.json"
reach "a page of the brain keeps running the brain" "$(areas brain web e2e)" "Brain/web/src/main.tsx"
reach "the rest of a C# service runs it" "$(areas e2e dotnet=devflow)" "devflow/src/DevFlow/Program.cs"
# The worker, the machine program and a C# service's tests run on no platform e2e starts.
reach "the worker sets no e2e" "$(areas dotnet=devflow)" "devflow/src/DevFlow.Worker/Program.cs"
reach "the machine program sets no e2e" "$(areas dotnet=devflow)" "devflow/src/DevFlow.Machine/Program.cs"
reach "Dev flow's tests alone set no e2e" "$(areas dotnet=devflow)" "devflow/tests/DevFlow.Tests/Support.cs
devflow/tests/DevFlow.Worker.Tests/RunnerTests.cs"
reach "Review's tests alone set no e2e" "$(areas dotnet=review)" "review/tests/Review.Tests/DeckTests.cs"
reach "the protocol the service reads still sets e2e" "$(areas e2e dotnet=devflow)" "devflow/src/DevFlow.Protocol/CheckFailures.cs"
reach "a folder named like the worker's is the service's" "$(areas e2e dotnet=devflow)" "devflow/src/DevFlow.WorkerX/x.cs"

# a contract reaches who reads it
reach "a contract reaches who reads it: token" "$(areas core canary brain libs e2e dotnet=review,devflow,agents,notifications)" "contracts/token/token.jwt"
reach "a contract reaches who reads it: display" "$(areas core canary e2e dotnet=review,devflow,agents,notifications)" "contracts/display/x.json"
reach "a contract reaches who reads it: brain" "$(areas brain web e2e dotnet=review)" "contracts/brain/openapi.json"
reach "a contract reaches who reads it: review" "$(areas web e2e dotnet=review)" "contracts/review/openapi.json"
reach "a contract reaches who reads it: devflow" "$(areas web e2e dotnet=devflow)" "contracts/devflow/openapi.json"
reach "a contract reaches who reads it: github" "$(areas dotnet=devflow)" "contracts/github/pull.json"
reach "a contract reaches who reads it: notifications" "$(areas web e2e dotnet=devflow,notifications)" "contracts/notifications/openapi.json"
reach "a contract folder no rule names runs everything" "$everything" "contracts/newthing/x.json"
bad=""
for dir in "$here"/../../contracts/*/; do
  name="$(basename "$dir")"
  got="$(printf 'contracts/%s/x' "$name" | bash "$real" 2>&1 >/dev/null)"
  [ -z "$got" ] || bad="$bad $name"
done
if [ -z "$bad" ]; then
  echo "ok   every folder of contracts/ has a rule"; pass=$((pass + 1))
else
  echo "FAIL every folder of contracts/ has a rule: none for$bad"; fail=$((fail + 1))
fi

# a workflow reaches its own area
reach "a workflow reaches its own area: core.yml" "$(areas core scripts)" ".github/workflows/core.yml"
reach "a workflow reaches its own area: canary.yml" "$(areas canary scripts)" ".github/workflows/canary.yml"
reach "a workflow reaches its own area: brain.yml" "$(areas brain scripts)" ".github/workflows/brain.yml"
reach "a workflow reaches its own area: libs.yml" "$(areas libs scripts)" ".github/workflows/libs.yml"
reach "a workflow reaches its own area: web.yml" "$(areas web scripts)" ".github/workflows/web.yml"
reach "a workflow reaches its own area: e2e.yml" "$(areas e2e scripts)" ".github/workflows/e2e.yml"
reach "a workflow reaches its own area: dotnet.yml, every C# service" "$(areas scripts dotnet=review,devflow,agents,notifications)" ".github/workflows/dotnet.yml"
reach "a workflow reaches its own area: hosted.yml" "$(areas scripts hosted)" ".github/workflows/hosted.yml"
reach "a workflow reaches its own area: nightly.yml, scripts alone" "$(areas scripts)" ".github/workflows/nightly.yml"
reach "a workflow reaches its own area: ci.yml, everything" "$everything" ".github/workflows/ci.yml"
reach "a workflow reaches its own area: one no rule names, everything" "$everything" ".github/workflows/new.yml"
reach "anything else under .github/ is named by no rule" "$everything" ".github/CODEOWNERS"
bad=""
for wf in "$here"/../../.github/workflows/*; do
  name="$(basename "$wf")"
  [ "$name" = ci.yml ] && continue
  got="$(summary ".github/workflows/$name")"
  [ "$got" != "$everything" ] || bad="$bad $name"
done
if [ -z "$bad" ]; then
  echo "ok   every workflow but ci.yml has a rule of its own"; pass=$((pass + 1))
else
  echo "FAIL every workflow but ci.yml has a rule of its own: none for$bad"; fail=$((fail + 1))
fi

# the seed, demo/, reaches e2e, whose suite runs its tests and whose whole run tries the start
reach "the seed reaches e2e: demo/seed" "$(areas e2e)" "demo/seed"
reach "the seed reaches e2e: its data" "$(areas e2e)" "demo/data/review.json"
reach "the seed reaches e2e: its tests" "$(areas e2e)" "demo/tests/test_seed.py"

# agents' files reach the scripts
reach "agents' files reach the scripts: .claude/" "$(areas scripts)" ".claude/skills/plan-feature/SKILL.md"
reach "agents' files reach the scripts: .claude/settings.json" "$(areas scripts)" ".claude/settings.json"
reach "agents' files reach the scripts: AGENTS.md" "$(areas scripts)" "AGENTS.md"
reach "agents' files reach the scripts: CLAUDE.md" "$(areas scripts)" "CLAUDE.md"

# .devflow/: in CI the scripts and Dev flow's C# tests; on a worker, everything.
reach ".devflow/ in CI runs the scripts and Dev flow's C# tests" "$(areas scripts dotnet=devflow)" ".devflow/check.sh"
reach ".devflow/ on a worker runs everything" "$everything" ".devflow/check.sh" --worker
reach "--worker reads every other path as CI does" "$(areas web e2e)" "devflow/web/src/x.tsx" --worker
reach "the files at the top a rule names" "$(areas hosted)" ".dockerignore
.gitignore"

# a path no rule names runs everything
reach "a path no rule names runs everything: a new folder at the top" "$everything" "newthing/x.txt"
reach "a path no rule names runs everything: a new file at the top" "$everything" "README.md"
reach "a path no rule names runs everything, together with a known path" "$everything" "docs/README.md
newthing/x.txt
Core/src/main.rs"
said="$(printf 'newthing/x.txt\nCore/src/main.rs\n' | bash "$real" 2>&1 >/dev/null)"
if [ "$said" = "changed-areas: no rule names newthing/x.txt, so everything runs" ]; then
  echo "ok   a path no rule names is said, by name"; pass=$((pass + 1))
else
  echo "FAIL a path no rule names is said, by name"; echo "     said: $said"; fail=$((fail + 1))
fi

# every path in the repository is placed: every file git tracks is named by a rule, so a new folder
# fails here until it has one.
if tracked="$(git -C "$here/../.." ls-files)" && [ -n "$tracked" ]; then
  said="$(printf '%s\n' "$tracked" | bash "$real" 2>&1 >/dev/null)"
  if [ -z "$said" ]; then
    echo "ok   every path in the repository is placed"; pass=$((pass + 1))
  else
    echo "FAIL every path in the repository is placed"; printf '%s\n' "$said" | sed 's/^/     /'; fail=$((fail + 1))
  fi
else
  echo "FAIL every path in the repository is placed: git ls-files listed nothing"; fail=$((fail + 1))
fi

# CI and the check pick the same: ci.yml and check.sh both take their browser tests from e2e-scope.sh
# and their areas from this script, and neither has a rule of its own for a path, a case pattern
# naming a folder, nor a step that runs e2e's whole suite for a change on its own.
ci="$here/../../.github/workflows/ci.yml"
chk="$here/../../.devflow/check.sh"
bad=""
for file in "$ci" "$chk"; do
  grep -q 'scripts/dev/e2e-scope\.sh' "$file" || bad="$bad"$'\n'"     $(basename "$file") does not call e2e-scope.sh"
  grep -q 'scripts/ci/changed-areas\.sh' "$file" || bad="$bad"$'\n'"     $(basename "$file") does not call changed-areas.sh"
  rules="$(grep -vE '^[[:space:]]*#' "$file" | grep -nE '[A-Za-z0-9_.-]+/\*[^)]*\)' || true)"
  [ -z "$rules" ] || bad="$bad"$'\n'"     $(basename "$file") has a rule of its own: $rules"
done
grep -q 'placed' "$chk" && bad="$bad"$'\n'"     check.sh still has placed"
grep -q -- '--worker' "$chk" || bad="$bad"$'\n'"     check.sh does not read the paths as a worker"
if [ -z "$bad" ]; then
  echo "ok   CI and the check pick the same"; pass=$((pass + 1))
else
  echo "FAIL CI and the check pick the same$bad"; fail=$((fail + 1))
fi
echo "$pass passed, $fail failed"
[ "$fail" -eq 0 ]
