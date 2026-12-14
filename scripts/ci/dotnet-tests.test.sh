#!/usr/bin/env bash
# Offline tests for dotnet-tests.sh. `pick` runs in a throwaway repository holding copies of the
# scripts it calls, the real manifest and stand-in C# folders, so a case does not move when a real
# test file does; `run` runs there with a fake dotnet first on PATH that logs its call and writes
# the TRX a case gives it. One case reads the real .csproj files, so a new project reference fails
# it until the script's rules follow.
# Run: bash scripts/ci/dotnet-tests.test.sh
set -uo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
repo="$(cd "$here/../.." && pwd -P)"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
pass=0 fail=0

ok() { echo "ok   $1"; pass=$((pass + 1)); }
bad() { echo "FAIL $1"; shift; for l in "$@"; do echo "     $l"; done; fail=$((fail + 1)); }

# --- The stand-in repository ----------------------------------------------------------------
R="$tmp/repo"
mkdir -p "$R/scripts/ci" "$R/scripts/dev" "$R/infra"
cp "$here/dotnet-tests.sh" "$here/changed-areas.sh" "$R/scripts/ci/"
cp "$repo/scripts/dev/services.sh" "$R/scripts/dev/"
cp "$repo/infra/services.json" "$R/infra/"

# csproj <path> [test]: a project; a test one references the test SDK.
csproj() {
  mkdir -p "$(dirname "$R/$1")"
  if [ "${2:-}" = test ]; then
    echo '<Project><ItemGroup><PackageReference Include="Microsoft.NET.Test.Sdk" /></ItemGroup></Project>' > "$R/$1"
  else
    echo '<Project />' > "$R/$1"
  fi
}
# file <path>: its content on stdin.
file() { mkdir -p "$(dirname "$R/$1")"; cat > "$R/$1"; }

for p in DevFlow DevFlow.Protocol DevFlow.Worker DevFlow.Machine; do csproj "devflow/src/$p/$p.csproj"; done
for p in DevFlow.Tests DevFlow.Worker.Tests DevFlow.Machine.Tests; do csproj "devflow/tests/$p/$p.csproj" test; done
csproj review/src/Review/Review.csproj
csproj review/tests/Review.Tests/Review.Tests.csproj test
echo '<Solution />' > "$R/devflow/DevFlow.slnx"
mkdir -p "$R/devflow/machine" "$R/devflow/migrations"
echo x > "$R/devflow/worker.Dockerfile"; echo x > "$R/devflow/machine/install.sh"

file devflow/tests/DevFlow.Worker.Tests/RunnerTests.cs <<'EOF'
namespace DevFlow.Worker.Tests;

public sealed class RunnerTests
{
    [Fact]
    public void Runs() { }
}
EOF
file devflow/tests/DevFlow.Worker.Tests/WorkerSupport.cs <<'EOF'
namespace DevFlow.Worker.Tests;

internal static class WorkerSupport
{
    public static int Value => 1;
}
EOF
file devflow/tests/DevFlow.Machine.Tests/InstallTests.cs <<'EOF'
namespace DevFlow.Machine.Tests;

public sealed class InstallTests
{
    [Theory]
    [InlineData(1)]
    public void Installs(int n) { }
}
EOF
# A partial class in two files, the facts in one of them only.
file devflow/tests/DevFlow.Tests/Values/ProjectValuesTests.cs <<'EOF'
namespace DevFlow.Tests.Values;

/// <summary>Not a test: [Fact] in a comment.</summary>
public sealed partial class ProjectValuesTests
{
    internal static int Give() => 1;
}
EOF
file devflow/tests/DevFlow.Tests/Values/ProjectValuesTests.Jobs.cs <<'EOF'
namespace DevFlow.Tests.Values;

public sealed partial class ProjectValuesTests
{
    [Fact]
    public void Carries() { }
}
EOF
# Uses ProjectValuesTests by a member, so it runs when that class changes.
file devflow/tests/DevFlow.Tests/Values/ScrubTests.cs <<'EOF'
namespace DevFlow.Tests.Values;

public sealed class ScrubTests
{
    [Fact]
    public void Scrubs() => Assert.Equal(1, ProjectValuesTests.Give());
}
EOF
# Named like a test class, holding none.
file devflow/tests/DevFlow.Tests/BoardTests.cs <<'EOF'
namespace DevFlow.Tests;

internal static class BoardTests
{
    public static int Lane => 1;
}
EOF
file devflow/tests/DevFlow.Tests/Merging/MergeCheckTests.cs <<'EOF'
namespace DevFlow.Tests.Merging;

// ProjectValuesTests.Give in a comment is no use of it.
public sealed class MergeCheckTests
{
    [Fact]
    public void Merges() { }

    private sealed class Nested
    {
    }
}

file sealed class OnlyHere
{
}
EOF
file devflow/tests/DevFlow.Tests/Support.cs <<'EOF'
namespace DevFlow.Tests;

public static class Support
{
    public static int Ct => 1;
}
EOF
# A test class and a helper side by side: the helper makes the file shared.
file devflow/tests/DevFlow.Tests/IsolationTests.cs <<'EOF'
namespace DevFlow.Tests;

public sealed class IsolationTests
{
    [Fact]
    public void Isolates() { }
}

public static class Leaks
{
}
EOF
file devflow/tests/DevFlow.Tests/BaseTests.cs <<'EOF'
namespace DevFlow.Tests;

public abstract class BaseTests
{
    [Fact]
    public void Inherited() { }
}
EOF
file review/tests/Review.Tests/DeckTests.cs <<'EOF'
namespace Review.Tests;

public sealed class DeckTests
{
    [Fact]
    public void Deals() { }
}
EOF

# pick <name> <expected selection> <service dir> <paths, newline separated> [--worker]
pick() {
  local name="$1" want="$2" dir="$3" paths="$4" got
  shift 4
  got="$(printf '%s\n' "$paths" | bash "$R/scripts/ci/dotnet-tests.sh" pick "$@" "$dir" 2> /dev/null)"
  if [ "$got" = "$want" ]; then ok "$name"; else bad "$name" "expected: $want" "got:      $got"; fi
}

W=tests/DevFlow.Worker.Tests M=tests/DevFlow.Machine.Tests T=tests/DevFlow.Tests

# --- The worker and the machine program -------------------------------------------------------
pick "the worker runs its own tests" "$W" devflow "devflow/src/DevFlow.Worker/Runner.cs"
pick "the worker runs its own tests, with paths that reach no C# beside it" "$W" devflow "devflow/src/DevFlow.Worker/Runner.cs
docs/README.md
scripts/ci/ci-ok.sh
devflow/README.md
devflow/web/src/main.ts"
pick "the worker runs its own tests, by class for its own tests alone" "$W:DevFlow.Worker.Tests.RunnerTests" devflow \
  "devflow/tests/DevFlow.Worker.Tests/RunnerTests.cs"
pick "the worker runs its own tests, whole when its source changed too" "$W" devflow "devflow/tests/DevFlow.Worker.Tests/RunnerTests.cs
devflow/src/DevFlow.Worker/Runner.cs"
pick "the machine program runs its own tests" "$M" devflow "devflow/src/DevFlow.Machine/Program.cs"
pick "the machine program runs its own tests, by class for its own tests alone" "$M:DevFlow.Machine.Tests.InstallTests" devflow \
  "devflow/tests/DevFlow.Machine.Tests/InstallTests.cs"
pick "the worker and the machine program together" "$M $W" devflow "devflow/src/DevFlow.Machine/Program.cs
devflow/src/DevFlow.Worker/Runner.cs"

# --- The service ------------------------------------------------------------------------------
for p in devflow/src/DevFlow/Program.cs devflow/src/DevFlow.Protocol/CheckFailures.cs devflow/migrations/0042_x.sql \
  libs/dotnet/PlatformAuth/src/PlatformAuth/TokenVerifier.cs contracts/devflow/openapi.json contracts/github/x.json \
  contracts/token/token.jwt; do
  pick "the service runs every test: $p" all devflow "$p
devflow/src/DevFlow.Worker/Runner.cs"
done
pick "the service runs every test: .devflow/ in the worker's check" all devflow ".devflow/check.sh" --worker
pick "a contract review reads runs every review test" all review "contracts/review/openapi.json"

# --- Test classes -----------------------------------------------------------------------------
pick "changed test classes run alone" "$T:DevFlow.Tests.Merging.MergeCheckTests" devflow \
  "devflow/tests/DevFlow.Tests/Merging/MergeCheckTests.cs"
pick "changed test classes run alone, a partial class once and whole, with the class that uses it" \
  "$T:DevFlow.Tests.Values.ProjectValuesTests,DevFlow.Tests.Values.ScrubTests" devflow \
  "devflow/tests/DevFlow.Tests/Values/ProjectValuesTests.cs
devflow/tests/DevFlow.Tests/Values/ProjectValuesTests.Jobs.cs"
pick "changed test classes run alone, the part without facts finds its class" \
  "$T:DevFlow.Tests.Values.ProjectValuesTests,DevFlow.Tests.Values.ScrubTests" devflow \
  "devflow/tests/DevFlow.Tests/Values/ProjectValuesTests.cs"
pick "changed test classes run alone, from two projects" \
  "$T:DevFlow.Tests.Merging.MergeCheckTests,DevFlow.Tests.Values.ScrubTests $W:DevFlow.Worker.Tests.RunnerTests" devflow \
  "devflow/tests/DevFlow.Tests/Values/ScrubTests.cs
devflow/tests/DevFlow.Worker.Tests/RunnerTests.cs
devflow/tests/DevFlow.Tests/Merging/MergeCheckTests.cs"
pick "changed test classes run alone, in review too" "tests/Review.Tests:Review.Tests.DeckTests" review \
  "review/tests/Review.Tests/DeckTests.cs"

# --- Shared helpers ---------------------------------------------------------------------------
pick "a shared helper runs every project that uses it" all devflow "devflow/tests/DevFlow.Tests/Support.cs"
pick "a shared helper runs every project that uses it, read from the file and not its name" all devflow \
  "devflow/tests/DevFlow.Tests/BoardTests.cs"
pick "a shared helper runs every project that uses it, a test file that declares one too" all devflow \
  "devflow/tests/DevFlow.Tests/IsolationTests.cs"
pick "a shared helper runs every project that uses it, an abstract test class" all devflow \
  "devflow/tests/DevFlow.Tests/BaseTests.cs"
pick "a shared helper runs every project that uses it, the harness's project file" all devflow \
  "devflow/tests/DevFlow.Tests/DevFlow.Tests.csproj"
pick "a shared helper runs every project that uses it, the worker's own" "$W" devflow \
  "devflow/tests/DevFlow.Worker.Tests/WorkerSupport.cs"
pick "a shared helper runs every project that uses it, the worker's answers" "$W" devflow \
  "devflow/tests/DevFlow.Worker.Tests/Claude/answer.json"

# --- Removed files ----------------------------------------------------------------------------
pick "a test file removed runs its project" "$T" devflow "devflow/tests/DevFlow.Tests/Gone/GoneTests.cs"
pick "a test file removed runs its project, the worker's" "$W" devflow "devflow/tests/DevFlow.Worker.Tests/GoneTests.cs"

# --- Anything else ----------------------------------------------------------------------------
for p in devflow/worker.Dockerfile devflow/machine/install.sh devflow/DevFlow.slnx devflow/Directory.Packages.props \
  devflow/tests/image/base-image.test.sh devflow/new-folder/x .github/workflows/dotnet.yml infra/services.json \
  no-rule-names-this/x; do
  pick "anything else under the service runs every test: $p" all devflow "$p
devflow/src/DevFlow.Worker/Runner.cs"
done
out="$(printf 'devflow/x\n' | bash "$R/scripts/ci/dotnet-tests.sh" pick review 2> /dev/null)"
[ "$out" = all ] && ok "a path of another C# service does not narrow this one" || bad "a path of another C# service does not narrow this one" "got: $out"

# --- Usage ------------------------------------------------------------------------------------
bash "$R/scripts/ci/dotnet-tests.sh" pick < /dev/null > /dev/null 2>&1
[ "$?" = 2 ] && ok "pick without a folder is a usage error" || bad "pick without a folder is a usage error"
bash "$R/scripts/ci/dotnet-tests.sh" pick nowhere < /dev/null > /dev/null 2>&1
[ "$?" = 1 ] && ok "pick for a folder that is not there fails" || bad "pick for a folder that is not there fails"

# --- The rules agree with the references ------------------------------------------------------
# agreement <repository>: for every C# service of its manifest, every project's folder, its .csproj
# as the changed path, must pick at least every test project that references it, directly or
# through another, read from the .csproj files. Prints "checked <n>" and then each one not picked.
agreement() {
  local top="$1" refs="$tmp/refs" p pd r rd dir svc tests t got rel checked=0 missing=""
  : > "$refs"
  while IFS= read -r p; do
    pd="$(cd "$(dirname "$p")" && pwd -P)"
    while IFS= read -r r; do
      rd="$(cd "$pd/$(dirname "$r")" 2> /dev/null && pwd -P)" || continue
      echo "$pd $rd" >> "$refs"
    done < <(sed -n 's/.*<ProjectReference Include="\([^"]*\)".*/\1/p' "$p")
  done < <(find "$top" -name '*.csproj' -not -path '*/bin/*' -not -path '*/obj/*')
  # reaches <project folder> <folder>: whether the project references the folder, at any depth.
  reaches() {
    local seen=" $1 " todo="$1" next d to
    while [ -n "$todo" ]; do
      next=""
      for d in $todo; do
        while read -r _ to; do
          [ "$to" = "$2" ] && return 0
          case "$seen" in *" $to "*) ;; *) seen="$seen$to "; next="$next $to" ;; esac
        done < <(grep "^$d " "$refs")
      done
      todo="$next"
    done
    return 1
  }
  while IFS= read -r dir; do
    svc="$(cd "$top/$dir" && pwd -P)"
    tests=""
    for t in "$svc"/tests/*/*.csproj; do
      [ -f "$t" ] && grep -q Microsoft.NET.Test.Sdk "$t" && tests="$tests $(cd "$(dirname "$t")" && pwd -P)"
    done
    for p in "$svc"/src/*/*.csproj "$svc"/tests/*/*.csproj; do
      [ -f "$p" ] || continue
      pd="$(cd "$(dirname "$p")" && pwd -P)"
      got="$(printf '%s\n' "$dir/${p#"$svc"/}" | bash "$top/scripts/ci/dotnet-tests.sh" pick "$dir" 2> /dev/null)"
      checked=$((checked + 1))
      [ "$got" = all ] && continue
      for t in $tests; do
        if [ "$t" = "$pd" ] || reaches "$t" "$pd"; then
          rel="${t#"$svc"/}"
          case " $got " in *" $rel "*) ;; *) missing="$missing ${pd#"$svc"/}->$rel" ;; esac
        fi
      done
    done
  done < <(bash "$top/scripts/dev/services.sh" dotnet-services | jq -r .dir)
  echo "checked $checked"
  for r in $missing; do echo "$r"; done
}

got="$(agreement "$repo")"
if [ "$(head -n 1 <<< "$got")" != "checked 0" ] && [ "$(wc -l <<< "$got")" = 1 ] && [ "${got#checked }" -ge 8 ]; then
  ok "the rules agree with the references ($got projects)"
else
  bad "the rules agree with the references" "$got"
fi

# The same reading fails a reference the rules do not follow: a copy of the stand-ins, given the
# real project references, where the worker's tests reference the machine program too.
cp -R "$R" "$tmp/moved"
for p in $(cd "$repo" && find devflow review -name '*.csproj' -not -path '*/bin/*' -not -path '*/obj/*'); do
  cp "$repo/$p" "$tmp/moved/$p" 2> /dev/null
done
got="$(agreement "$tmp/moved")"
[ "$(wc -l <<< "$got")" = 1 ] && ok "the rules agree with the references, in the copy before the change" \
  || bad "the rules agree with the references, in the copy before the change" "$got"
sed -i.bak 's|<ProjectReference Include="../../src/DevFlow.Worker/DevFlow.Worker.csproj" />|&<ProjectReference Include="../../src/DevFlow.Machine/DevFlow.Machine.csproj" />|' \
  "$tmp/moved/devflow/tests/DevFlow.Worker.Tests/DevFlow.Worker.Tests.csproj"
got="$(agreement "$tmp/moved")"
if grep -qx 'src/DevFlow.Machine->tests/DevFlow.Worker.Tests' <<< "$got"; then
  ok "the rules agree with the references, and a new one fails until the rules follow"
else
  bad "the rules agree with the references, and a new one fails until the rules follow" "$got"
fi

# --- run --------------------------------------------------------------------------------------
mkdir -p "$tmp/bin"
cat > "$tmp/bin/dotnet" <<'FAKE'
#!/usr/bin/env bash
echo "dotnet $*" >> "$FAKE_LOG"
results=""
while [ "$#" -gt 0 ]; do
  [ "$1" = --results-directory ] && results="$2"
  shift
done
if [ -n "$results" ] && [ -n "${FAKE_TRX:-}" ]; then printf '%s\n' "$FAKE_TRX" > "$results/tests.trx"; fi
exit "${FAKE_EXIT:-0}"
FAKE
chmod +x "$tmp/bin/dotnet"
export FAKE_LOG="$tmp/calls"
# run_tests <selection>: rc and the calls, from the stand-in devflow folder.
run_tests() { : > "$FAKE_LOG"; (cd "$R/devflow" && PATH="$tmp/bin:$PATH" bash "$R/scripts/ci/dotnet-tests.sh" run "$1") > "$tmp/out" 2>&1; rc=$?; }
trx() { local c; for c in "$@"; do printf '<UnitTest><TestMethod className="%s" name="x" /></UnitTest>' "$c"; done; }

unset FAKE_TRX FAKE_EXIT
run_tests all
[ "$rc" = 0 ] && [ "$(cat "$FAKE_LOG")" = "dotnet test --no-build --no-restore -c Release" ] \
  && ok "all runs the solution, as dotnet.yml did" || bad "all runs the solution, as dotnet.yml did" "$(cat "$FAKE_LOG")"

run_tests "$W $M"
[ "$rc" = 0 ] && [ "$(cat "$FAKE_LOG")" = "dotnet test --no-build --no-restore -c Release $W
dotnet test --no-build --no-restore -c Release $M" ] \
  && ok "a project whole runs it alone" || bad "a project whole runs it alone" "$(cat "$FAKE_LOG")"

FAKE_TRX="$(trx DevFlow.Tests.A DevFlow.Tests.B+Inner)" run_tests "$T:DevFlow.Tests.A,DevFlow.Tests.B"
[ "$rc" = 0 ] && grep -qF -- "--filter FullyQualifiedName~DevFlow.Tests.A.|FullyQualifiedName~DevFlow.Tests.A+|FullyQualifiedName~DevFlow.Tests.B.|FullyQualifiedName~DevFlow.Tests.B+" "$FAKE_LOG" \
  && ok "classes run by a filter on their names" || bad "classes run by a filter on their names" "$(cat "$FAKE_LOG" "$tmp/out")"

FAKE_TRX="$(trx DevFlow.Tests.A)" run_tests "$T:DevFlow.Tests.A,DevFlow.Tests.Nowhere $W"
[ "$rc" = 1 ] && grep -q 'no test of DevFlow.Tests.Nowhere ran' "$tmp/out" && [ "$(wc -l < "$FAKE_LOG")" = 2 ] \
  && ok "a picked class that does not exist fails" || bad "a picked class that does not exist fails" "rc $rc" "$(cat "$tmp/out")"
FAKE_TRX="$(trx DevFlow.Tests.AB)" run_tests "$T:DevFlow.Tests.A"
[ "$rc" = 1 ] && ok "a picked class that does not exist fails, when only a longer name ran" || bad "a picked class that does not exist fails, when only a longer name ran" "rc $rc"
FAKE_TRX="" run_tests "$T:DevFlow.Tests.A"
[ "$rc" = 1 ] && ok "a picked class that does not exist fails, when nothing ran" || bad "a picked class that does not exist fails, when nothing ran" "rc $rc"

FAKE_EXIT=1 FAKE_TRX="$(trx DevFlow.Tests.A)" run_tests "$T:DevFlow.Tests.A $W"
[ "$rc" = 1 ] && [ "$(wc -l < "$FAKE_LOG")" = 2 ] && ok "a failing project fails the run, and the rest still run" \
  || bad "a failing project fails the run, and the rest still run" "rc $rc"

for s in "" "tests/x;rm" "../x" "tests/X:A B"; do
  run_tests "$s"
  [ "$rc" != 0 ] && [ ! -s "$FAKE_LOG" ] && ok "a selection it cannot read runs nothing: '$s'" || bad "a selection it cannot read runs nothing: '$s'" "rc $rc"
done

# --- CI, the check and the gate run what it picks ----------------------------------------------
# ci.yml, .devflow/check.sh and scripts/dev/gate.sh pick with this script, and dotnet.yml and the
# dotnet areas of the check and the gate run its selection through it, never `dotnet test` of their
# own, so the worker and CI choose the same tests.
bad_callers=""
for f in .github/workflows/ci.yml .devflow/check.sh scripts/dev/gate.sh; do
  grep -vE '^[[:space:]]*#' "$repo/$f" | grep -q 'scripts/ci/dotnet-tests\.sh pick' || bad_callers="$bad_callers $f:pick"
done
grep -q 'tests: ${{ fromJSON(needs.changes.outputs.dotnet_tests)\[matrix.service.name\]' "$repo/.github/workflows/ci.yml" \
  || bad_callers="$bad_callers ci.yml:matrix"
for f in .github/workflows/dotnet.yml .devflow/check.sh scripts/dev/gate.sh; do
  case "$f" in
    *.yml) body="$(grep -vE '^[[:space:]]*#' "$repo/$f")" ;;
    *) body="$(sed -n '/^dotnet_area()/,/^}/p' "$repo/$f" | grep -vE '^[[:space:]]*#')" ;;
  esac
  grep -q 'scripts/ci/dotnet-tests\.sh" run' <<< "$body" || bad_callers="$bad_callers $f:run"
  grep -q 'dotnet test' <<< "$body" && bad_callers="$bad_callers $f:own-dotnet-test"
done
if [ -z "$bad_callers" ]; then ok "CI, the check and the gate run what it picks"; else bad "CI, the check and the gate run what it picks" "$bad_callers"; fi

echo "$pass passed, $fail failed"
[ "$fail" = 0 ]
