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
cp "$here/dotnet-tests.sh" "$here/changed-areas.sh" "$here/parts.sh" "$R/scripts/ci/"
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
# Used with a namespace before its name, as RunSettingsTests uses Jobs.JobModelTests.EachKind.
file devflow/tests/DevFlow.Tests/Jobs/JobModelTests.cs <<'EOF'
namespace DevFlow.Tests.Jobs;

public sealed class JobModelTests
{
    [Fact]
    public void Models() { }

    internal static void EachKind() { }
}
EOF
file devflow/tests/DevFlow.Tests/Projects/RunSettingsTests.cs <<'EOF'
namespace DevFlow.Tests.Projects;

public sealed class RunSettingsTests
{
    [Fact]
    public void Settles() => Jobs.JobModelTests.EachKind();
}
EOF
# Used through `using static`, its members then called without its name.
file devflow/tests/DevFlow.Tests/Setup/SetupRunTests.cs <<'EOF'
namespace DevFlow.Tests.Setup;

public sealed class SetupRunTests
{
    [Fact]
    public void Runs() { }

    internal static int Next() => 1;
}
EOF
file devflow/tests/DevFlow.Tests/Fixes/FixTests.cs <<'EOF'
using static DevFlow.Tests.Setup.SetupRunTests;

namespace DevFlow.Tests.Fixes;

public sealed class FixTests
{
    [Fact]
    public void Fixes() => Assert.Equal(1, Next());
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
pick "changed test classes run alone, with the class that uses it with a namespace before its name" \
  "$T:DevFlow.Tests.Jobs.JobModelTests,DevFlow.Tests.Projects.RunSettingsTests" devflow \
  "devflow/tests/DevFlow.Tests/Jobs/JobModelTests.cs"
pick "changed test classes run alone, with the class that uses it by using static" \
  "$T:DevFlow.Tests.Fixes.FixTests,DevFlow.Tests.Setup.SetupRunTests" devflow \
  "devflow/tests/DevFlow.Tests/Setup/SetupRunTests.cs"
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
# The built test program asked for its tests answers from the list the case wrote for it.
if [ "${2:-}" = -list ]; then
  printf 'xUnit.net v3 In-Process Runner v4.0.3 (64-bit .NET 10.0.16)\n\n'
  cat "$FAKE_LISTS/$(basename "$1" .dll)" 2> /dev/null
  exit "${FAKE_LIST_EXIT:-0}"
fi
echo "dotnet $*" >> "$FAKE_LOG"
results=""
while [ "$#" -gt 0 ]; do
  [ "$1" = --results-directory ] && results="$2"
  shift
done
if [ -n "$results" ] && [ -n "${FAKE_TRX:-}" ]; then printf '%s\n' "$FAKE_TRX" > "$results/tests.trx"; fi
# Results too long for one environment string, which Linux caps at 128 KB, come as a file.
if [ -n "$results" ] && [ -n "${FAKE_TRX_FILE:-}" ]; then cp "$FAKE_TRX_FILE" "$results/tests.trx"; fi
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

# A grep -q reading a pipe stops at its first match, the grep writing into it is killed by
# SIGPIPE, and under pipefail the pipe fails though the class ran: it takes many results.
for _ in $(seq 1 5000); do trx DevFlow.Tests.A; echo; done > "$tmp/many.trx"
FAKE_TRX_FILE="$tmp/many.trx" run_tests "$T:DevFlow.Tests.A"
[ "$rc" = 0 ] && ok "a class with thousands of results ran" || bad "a class with thousands of results ran" "rc $rc" "$(cat "$tmp/out")"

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

# --- Parts ------------------------------------------------------------------------------------
# divide <i>/<n> reads "<weight> <project> <class>" lines and prints the "<project> <class>" lines
# of its part.
classes=""
for c in $(seq 1 23); do classes="$classes$(( (c * 7) % 11 + 1 )) tests/DevFlow.Tests DevFlow.Tests.C$c"$'\n'; done
classes="${classes}3 tests/DevFlow.Worker.Tests DevFlow.Worker.Tests.C1"$'\n'"1 tests/DevFlow.Machine.Tests DevFlow.Machine.Tests.C1"$'\n'
want="$(printf '%s' "$classes" | cut -d' ' -f2- | LC_ALL=C sort)"
problems=""
for n in 1 2 3 4 5 6; do
  got=""
  for i in $(seq 1 "$n"); do
    part="$(printf '%s' "$classes" | bash "$R/scripts/ci/dotnet-tests.sh" divide "$i/$n")" || problems="$problems $i/$n:rc"
    [ -n "$part" ] || problems="$problems $i/$n:empty"
    got="$got$part"$'\n'
  done
  [ "$(printf '%s' "$got" | grep -v '^$' | LC_ALL=C sort)" = "$want" ] || problems="$problems $n:not-each-once"
done
# The same list in another order makes the same parts, since every part divides it for itself.
a="$(printf '%s' "$classes" | bash "$R/scripts/ci/dotnet-tests.sh" divide 2/4)"
b="$(printf '%s' "$classes" | sort -r | bash "$R/scripts/ci/dotnet-tests.sh" divide 2/4)"
[ "$a" = "$b" ] || problems="$problems order"
# The heaviest go to the lightest part: three classes of 5, 4 and 3 tests over two parts.
a="$(printf '5 p A\n4 p B\n3 p C\n' | bash "$R/scripts/ci/dotnet-tests.sh" divide 2/2)"
[ "$a" = "p B
p C" ] || problems="$problems balance:$a"
[ -z "$problems" ] && ok "every class is in exactly one part" || bad "every class is in exactly one part" "$problems"

for p in 0/4 5/4 x 2 1/0 ""; do
  printf '1 p A\n' | bash "$R/scripts/ci/dotnet-tests.sh" divide "$p" > /dev/null 2>&1
  [ "$?" = 2 ] && ok "a part it cannot read is a usage error: '$p'" || bad "a part it cannot read is a usage error: '$p'"
done

# parts.sh prints the parts a choice runs in, as the matrix of its jobs.
parts() { bash "$R/scripts/ci/parts.sh" "$@" 2>&1; }
problems=""
[ "$(parts dotnet devflow all)" = "[1,2,3,4]" ] || problems="$problems devflow-all:$(parts dotnet devflow all)"
[ "$(parts dotnet devflow "$W")" = "[1,2,3,4]" ] || problems="$problems devflow-whole"
[ "$(parts dotnet devflow "$T:DevFlow.Tests.A $W")" = "[1,2,3,4]" ] || problems="$problems devflow-mixed"
[ "$(parts e2e all)" = "[1,2,3,4]" ] || problems="$problems e2e-all"
[ "$(parts e2e "tests/test_devflow.py tests/test_look.py tests/test_front_page.py")" = "[1,2,3,4]" ] || problems="$problems e2e-devflow"
[ -z "$problems" ] && ok "a large choice is four parts" || bad "a large choice is four parts" "$problems"

problems=""
[ "$(parts dotnet devflow "$T:DevFlow.Tests.A,DevFlow.Tests.B")" = "[1]" ] || problems="$problems by-class:$(parts dotnet devflow "$T:DevFlow.Tests.A,DevFlow.Tests.B")"
[ "$(parts dotnet devflow "$T:DevFlow.Tests.A $M:DevFlow.Machine.Tests.B")" = "[1]" ] || problems="$problems by-class-two"
[ "$(parts dotnet review all)" = "[1]" ] || problems="$problems review"
[ "$(parts e2e "tests/test_review.py tests/test_look.py tests/test_front_page.py")" = "[1]" ] || problems="$problems e2e-review"
[ "$(parts e2e "tests/test_canary.py")" = "[1]" ] || problems="$problems e2e-short"
[ "$(parts e2e none)" = "[1]" ] || problems="$problems e2e-none"
[ -z "$problems" ] && ok "a small choice is one job" || bad "a small choice is one job" "$problems"

for a in "dotnet devflow" "dotnet nowhere all" "e2e" "x all" ""; do
  # shellcheck disable=SC2086
  bash "$R/scripts/ci/parts.sh" $a > /dev/null 2>&1
  [ "$?" != 0 ] && ok "parts.sh fails on what it cannot read: '$a'" || bad "parts.sh fails on what it cannot read: '$a'"
done

# run --part <i>/<n> lists the classes of the built test programs, divides them and runs its part's
# by class, so every class runs in one part and a new one is never left out.
export FAKE_LISTS="$tmp/lists"
mkdir -p "$FAKE_LISTS"
for p in DevFlow.Tests DevFlow.Worker.Tests DevFlow.Machine.Tests; do
  mkdir -p "$R/devflow/tests/$p/bin/Release/net10.0"
  : > "$R/devflow/tests/$p/bin/Release/net10.0/$p.dll"
done
{
  for c in A B C D E F G; do for m in 1 2 3; do echo "DevFlow.Tests.Some.${c}Tests.M$m"; done; done
  echo "DevFlow.Tests.Nested+Inner.M1"
  echo "DevFlow.Tests.Nested.M2"
} > "$FAKE_LISTS/DevFlow.Tests"
printf 'DevFlow.Worker.Tests.RunnerTests.Runs\nDevFlow.Worker.Tests.RunnerTests.Stops\n' > "$FAKE_LISTS/DevFlow.Worker.Tests"
printf 'DevFlow.Machine.Tests.InstallTests.Installs\n' > "$FAKE_LISTS/DevFlow.Machine.Tests"
every="DevFlow.Machine.Tests.InstallTests DevFlow.Tests.Nested DevFlow.Tests.Some.ATests DevFlow.Tests.Some.BTests DevFlow.Tests.Some.CTests DevFlow.Tests.Some.DTests DevFlow.Tests.Some.ETests DevFlow.Tests.Some.FTests DevFlow.Tests.Some.GTests DevFlow.Worker.Tests.RunnerTests"
# ran: the classes the calls in the log filtered on.
ran() { grep -oE 'FullyQualifiedName~[A-Za-z0-9_.]+\.(\||$| )' "$FAKE_LOG" | sed -E 's/^FullyQualifiedName~//; s/\.[| ]?$//'; }
run_part() { : > "$FAKE_LOG"; (cd "$R/devflow" && PATH="$tmp/bin:$PATH" bash "$R/scripts/ci/dotnet-tests.sh" run --part "$1" "$2") > "$tmp/out" 2>&1; rc=$?; }
problems="" all_ran=""
for i in 1 2 3 4; do
  # shellcheck disable=SC2086
  FAKE_TRX="$(trx $every)" run_part "$i/4" all
  [ "$rc" = 0 ] || problems="$problems $i:rc=$rc:$(cat "$tmp/out")"
  grep -q -- '--no-build --no-restore -c Release tests/' "$FAKE_LOG" || problems="$problems $i:not-by-project"
  all_ran="$all_ran$(ran)"$'\n'
done
[ "$(printf '%s' "$all_ran" | grep -v '^$' | sort | paste -sd' ' -)" = "$every" ] || problems="$problems ran:$(printf '%s' "$all_ran" | sort | paste -sd' ' -)"
[ -z "$problems" ] && ok "a part runs its share of every class the built programs list" || bad "a part runs its share of every class the built programs list" "$problems"

# A selection of a project whole and classes of another is divided the same way: the whole one's
# classes as listed, and only the classes picked of the other.
all_ran=""
for i in 1 2; do
  # shellcheck disable=SC2086
  FAKE_TRX="$(trx $every)" run_part "$i/2" "$T:DevFlow.Tests.Some.ATests $W"
  all_ran="$all_ran$(ran)"$'\n'
done
[ "$(printf '%s' "$all_ran" | grep -v '^$' | sort | paste -sd' ' -)" = "DevFlow.Tests.Some.ATests DevFlow.Worker.Tests.RunnerTests" ] \
  && ok "a part of a selection runs only what it picked" || bad "a part of a selection runs only what it picked" "$all_ran"

FAKE_TRX="" run_part 1/1 all
[ "$rc" = 0 ] && [ "$(cat "$FAKE_LOG")" = "dotnet test --no-build --no-restore -c Release" ] \
  && ok "one part is the run without parts" || bad "one part is the run without parts" "$(cat "$FAKE_LOG")"

# Fails closed: a program that lists nothing, or cannot be asked, never passes by running nothing.
mv "$FAKE_LISTS/DevFlow.Worker.Tests" "$tmp/kept"; : > "$FAKE_LISTS/DevFlow.Worker.Tests"
run_part 1/4 all
[ "$rc" != 0 ] && [ ! -s "$FAKE_LOG" ] && ok "a program that lists no test fails the part" || bad "a program that lists no test fails the part" "rc $rc" "$(cat "$tmp/out")"
mv "$tmp/kept" "$FAKE_LISTS/DevFlow.Worker.Tests"
FAKE_LIST_EXIT=1 run_part 1/4 all
[ "$rc" != 0 ] && [ ! -s "$FAKE_LOG" ] && ok "a program that cannot list fails the part" || bad "a program that cannot list fails the part" "rc $rc"
rm "$R/devflow/tests/DevFlow.Machine.Tests/bin/Release/net10.0/DevFlow.Machine.Tests.dll"
run_part 1/4 all
[ "$rc" != 0 ] && grep -q 'not built' "$tmp/out" && ok "a test program that was not built fails the part" || bad "a test program that was not built fails the part" "rc $rc" "$(cat "$tmp/out")"
for p in 0/4 5/4 x; do
  run_part "$p" all
  [ "$rc" = 2 ] && ok "run with a part it cannot read is a usage error: '$p'" || bad "run with a part it cannot read is a usage error: '$p'" "rc $rc"
done

# --- CI, the check and the gate run what it picks ----------------------------------------------
# ci.yml, .devflow/check.sh and scripts/dev/gate.sh pick with this script, and dotnet.yml and the
# dotnet areas of the check and the gate run its selection through it, never `dotnet test` of their
# own, so the worker and CI choose the same tests.
bad_callers=""
for f in .github/workflows/ci.yml .devflow/check.sh scripts/dev/gate.sh; do
  grep -vE '^[[:space:]]*#' "$repo/$f" | grep 'scripts/ci/dotnet-tests\.sh pick' > /dev/null || bad_callers="$bad_callers $f:pick"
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
