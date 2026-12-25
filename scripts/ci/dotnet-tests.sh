#!/usr/bin/env bash
# Which of a C# service's test projects a change runs, each whole or by class, and running them.
#
#   bash scripts/ci/dotnet-tests.sh pick [--worker] <service dir> < paths
#   bash scripts/ci/dotnet-tests.sh run <selection>          from the service's folder
#
# `pick` reads changed paths on stdin, one per line, relative to the repository's root, and prints
# one line, the selection: `all`, every test project whole, or items separated by spaces, each a
# test project's folder relative to the service's, such as `tests/DevFlow.Worker.Tests`, whole, or
# that folder, a colon and the classes it runs, separated by commas, such as
# `tests/DevFlow.Tests:DevFlow.Tests.Values.ProjectValuesTests`. A selection that names every test
# project whole is printed as `all`. --worker reads the paths outside the folder rules as
# changed-areas.sh --worker does, for .devflow/check.sh.
#
# The rules, a path at a time; a path a rule cannot place picks everything:
#   a folder of the table below, a source project's or a test project's
#                        the test projects the table lists for it, whole. The table is checked
#                        against the .csproj files by dotnet-tests.test.sh, so a new reference
#                        fails there until the table follows.
#   a .cs file of a test project that holds test classes
#                        those classes, in its project, each whole, a partial class once and with
#                        every file of it, and each class whose file uses a picked class: a test
#                        class can lend a helper to another. A use is either form, on a line that
#                        is not a // comment:
#                          by a member, `Name.Member`, with or without a namespace before the
#                          name, as ProjectValueJobTests uses ProjectValuesTests.Give and
#                          RunSettingsTests uses Jobs.JobModelTests.EachKind;
#                          `using static`, as FixTests has `using static
#                          DevFlow.Tests.Setup.SetupRunTests;` and calls its members bare.
#                        A use is matched by the class's own name, so a class of the same name in
#                        another namespace picks too, which runs more and never less. A file that
#                        uses it and holds no test class picks its folder's projects whole.
#   a file of a test project that holds no test class
#                        the projects the table lists for its folder, whole: a shared helper runs
#                        every project that uses it.
#   a file of a test project that is gone
#                        its project, whole, since what it held cannot be read any more.
#   anything else        all, when changed-areas.sh runs the service for it: the service's own
#                        source, which is not divided by folder since its folders call each other,
#                        its migrations, a Dockerfile, a solution file, libs/dotnet/, a contract it
#                        reads, .devflow/ and the rest. A path changed-areas.sh does not run the
#                        service for, such as its README or web/, picks nothing here.
#
# A file holds test classes when it declares, at the top level of a file scoped namespace, only
# classes holding a [Fact] or a [Theory], or partial parts of such a class whose facts are in
# another of the project's files, and types declared `file`, which nothing else can use. Anything
# else declared there, an abstract test class among them, whose tests run under the classes that
# inherit it, makes it a helper. Which classes a file holds is read from the file, never from its
# name, and a file this reading cannot place is a helper.
#
# `run` runs `dotnet test --no-build --no-restore -c Release`, as dotnet.yml always has: on the
# whole solution for `all`, otherwise once per item, by class with a filter on the fully qualified
# name. A run by class fails when a class it picked ran no test, so a selection that matches nothing
# never passes by testing nothing. Every item runs even after one fails.
#
# Used by ci.yml's `changes` job and dotnet.yml, by .devflow/check.sh and by scripts/dev/gate.sh.
# Written for bash 3.2, the one macOS ships, for gate.sh on the Mac mini. Needs jq.
# Exit codes: 0 ok, 1 a test failed or a path cannot be read, 2 usage.
set -uo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
root="$(cd "$here/../.." && pwd -P)"

usage() {
  echo "usage: dotnet-tests.sh pick [--worker] <service dir> < paths | run [--part <i>/<n>] <selection> | divide <i>/<n> < classes" >&2
  exit 2
}

# rules <service dir>: "<folder> <test project>..." per line, folders relative to the service's.
# A source project's folder lists every test project that references it, directly or through
# another; a test project's folder itself and every test project that references it. A folder
# not listed, the service's own source among them, runs every test.
rules() {
  case "$1" in
    devflow)
      echo "src/DevFlow.Worker tests/DevFlow.Worker.Tests"
      echo "src/DevFlow.Machine tests/DevFlow.Machine.Tests"
      echo "tests/DevFlow.Tests tests/DevFlow.Tests tests/DevFlow.Worker.Tests tests/DevFlow.Machine.Tests"
      echo "tests/DevFlow.Worker.Tests tests/DevFlow.Worker.Tests"
      echo "tests/DevFlow.Machine.Tests tests/DevFlow.Machine.Tests"
      ;;
    review)
      echo "tests/Review.Tests tests/Review.Tests"
      ;;
    agents)
      echo "tests/Agents.Tests tests/Agents.Tests"
      ;;
  esac
}

# test_projects <service dir>: the folder of each test project, relative to the service's: a
# project under tests/ that references the test SDK.
test_projects() {
  local f
  for f in "$root/$1"/tests/*/*.csproj; do
    [ -f "$f" ] || continue
    grep -q 'Microsoft.NET.Test.Sdk' "$f" || continue
    f="${f#"$root/$1"/}"
    echo "${f%/*}"
  done
}

# types <file>: what the file declares at the top level, one "<fully qualified name> <flags>" per
# line, the flags t when it holds a [Fact] or a [Theory], p partial, a abstract, f file, c a class;
# or the single line `?` for a file this cannot read: a block namespace.
types() {
  awk '
    function flush() { if (name != "") print name " " flags (tests ? "t" : ""); name = ""; tests = 0 }
    /^[ \t]*\/\// { next }
    /^namespace[ \t]+[A-Za-z0-9_.]+[ \t]*;/ { ns = $2; sub(/;.*$/, "", ns); next }
    /^[ \t]*namespace[ \t]/ { bad = 1; next }
    /^((public|internal|private|protected|sealed|static|partial|abstract|file|readonly|ref|unsafe|new) +)*(class|record|struct|interface|enum|delegate) / {
      flush()
      line = $0
      flags = ""
      if (line ~ /(^| )partial /) flags = flags "p"
      if (line ~ /(^| )abstract /) flags = flags "a"
      if (line ~ /(^| )file /) flags = flags "f"
      if (line ~ /(^| )class / && line !~ /(^| )record /) flags = flags "c"
      if (line ~ /(^| )record class /) flags = flags "c"
      sub(/^((public|internal|private|protected|sealed|static|partial|abstract|file|readonly|ref|unsafe|new) +)*/, "", line)
      if (line ~ /^delegate /) { name = "delegate"; flags = flags "d"; next }
      sub(/^(class|record|struct|interface|enum) +((class|struct) +)?/, "", line)
      match(line, /^[A-Za-z_][A-Za-z0-9_]*/)
      name = substr(line, 1, RLENGTH)
      if (ns != "") name = ns "." name
      next
    }
    /^[ \t]+\[(Fact|Theory)([](,]|$)/ { if (name != "") tests = 1 }
    END { flush(); if (bad) print "?" }
  ' "$1"
}

# has_tests_elsewhere <project folder> <fully qualified name>: whether another file of the project
# declares the same partial class with a test in it.
has_tests_elsewhere() {
  # The types are read whole first: grep -q at the end of a pipe stops at its first match, and
  # under pipefail the writer it leaves killed by SIGPIPE fails the pipe, as if nothing matched.
  local simple="${2##*.}" f list
  while IFS= read -r f; do
    [ -n "$f" ] || continue
    list="$(types "$f")"
    grep -qE "^$(printf '%s' "$2" | sed 's/\./\\./g') [a-z]*t" <<< "$list" && return 0
  done < <(grep -rlE --include='*.cs' "(^| )partial (.* )?class $simple([^A-Za-z0-9_]|$)" "$1" 2> /dev/null)
  return 1
}

# test_classes <file> <project folder>: the file's test classes, one per line, or nothing when it
# holds anything else, and so is a helper.
test_classes() {
  local list name flags out=""
  list="$(types "$1")"
  [ -n "$list" ] || return 0
  while read -r name flags; do
    [ "$name" = "?" ] && return 0
    case "$flags" in *f*) continue ;; esac
    case "$flags" in *c*) ;; *) return 0 ;; esac
    case "$flags" in *a*) return 0 ;; esac
    case "$flags" in
      *t*) ;;
      *p*) has_tests_elsewhere "$2" "$name" || return 0 ;;
      *) return 0 ;;
    esac
    out="$out$name"$'\n'
  done <<< "$list"
  printf '%s' "$out"
}

# --- pick --------------------------------------------------------------------------------------
# The picks, one "<project> *" (whole) or "<project> <class>" per line, or "ALL".
picks=""
add() { picks="$picks$1"$'\n'; }

# rule_of <path relative to the service>: the line of the table whose folder holds it, or nothing.
rule_of() {
  local folder rest
  while read -r folder rest; do
    [ -n "$folder" ] || continue
    case "$1" in "$folder"/*) echo "$folder $rest"; return ;; esac
  done <<< "$table"
}

# whole <rule line>: every project of the rule, whole.
whole() {
  local p
  for p in ${1#* }; do add "$p *"; done
}

# users <project folder> <class> <rule line>: picks what uses the class, by a member or by
# `using static`, in the projects of the rule.
users() {
  local simple="${2##*.}" p f rel rule cls
  for p in ${3#* }; do
    while IFS= read -r f; do
      [ -n "$f" ] || continue
      rel="${f#"$svc_root"/}"
      rule="$(rule_of "$rel")"
      [ -n "$rule" ] || { add ALL; return; }
      cls="$(test_classes "$f" "$svc_root/${rule%% *}")"
      if [ -z "$cls" ]; then
        whole "$rule"
      else
        while IFS= read -r c; do add "${rule%% *} $c"; done <<< "$cls"
      fi
    done < <(grep -rnE --include='*.cs' \
      -e "(^|[^A-Za-z0-9_.])([A-Za-z_][A-Za-z0-9_]*\.)*$simple\.[A-Za-z_]" \
      -e "^[[:space:]]*(global[[:space:]]+)?using[[:space:]]+static[[:space:]]+(global::)?([A-Za-z_][A-Za-z0-9_]*\.)*$simple[[:space:]]*;" \
      "$svc_root/$p" 2> /dev/null |
      grep -vE '^[^:]+:[0-9]+:[[:space:]]*//' | cut -d: -f1 | sort -u)
  done
}

pick() {
  local worker="" path rel rule folder cls c rest="" areas p project items="" every
  if [ "${1:-}" = --worker ]; then worker=--worker; shift; fi
  [ "$#" = 1 ] || usage
  svc="${1%/}"
  svc_root="$root/$svc"
  [ -d "$svc_root" ] || { echo "dotnet-tests: no folder $svc" >&2; exit 1; }
  table="$(rules "$svc")"
  projects="$(test_projects "$svc")"
  while IFS= read -r path || [ -n "$path" ]; do
    [ -n "$path" ] || continue
    case "$path" in
      "$svc"/*) rel="${path#"$svc"/}" ;;
      *) rest="$rest$path"$'\n'; continue ;;
    esac
    rule="$(rule_of "$rel")"
    if [ -z "$rule" ]; then rest="$rest$path"$'\n'; continue; fi
    folder="${rule%% *}"
    if ! grep -qxF "$folder" <<< "$projects"; then whole "$rule"; continue; fi
    # Gone: its project whole, since what it held cannot be read any more.
    if [ ! -e "$root/$path" ]; then add "$folder *"; continue; fi
    if [ "${path##*.}" != cs ]; then whole "$rule"; continue; fi
    cls="$(test_classes "$root/$path" "$svc_root/$folder")"
    if [ -z "$cls" ]; then whole "$rule"; continue; fi
    while IFS= read -r c; do
      add "$folder $c"
      users "$folder" "$c" "$rule"
    done <<< "$cls"
  done

  # The paths no rule here places, as changed-areas.sh reads them: every test when it runs this
  # service for one of them.
  if [ -n "$rest" ]; then
    areas="$(printf '%s' "$rest" | bash "$here/changed-areas.sh" $worker)" ||
      { echo "dotnet-tests: changed-areas.sh failed" >&2; exit 1; }
    if grep '^dotnet_services=' <<< "$areas" | cut -d= -f2- |
      jq -e --arg d "$svc" 'any(.[]; .dir == $d)' > /dev/null; then
      add ALL
    fi
  fi

  if grep -qx ALL <<< "$picks" || [ -z "$picks" ]; then echo all; return; fi
  every=1
  while IFS= read -r project; do
    [ -n "$project" ] || continue
    if grep -qxF "$project *" <<< "$picks"; then
      items="$items $project"
    elif grep -q "^$project " <<< "$picks"; then
      every=0
      items="$items $project:$(grep "^$project " <<< "$picks" | cut -d' ' -f2 | sort -u | paste -sd, -)"
    else
      every=0
    fi
  done <<< "$projects"
  if [ "$every" = 1 ]; then echo all; else echo "${items# }"; fi
}

# --- run ---------------------------------------------------------------------------------------
run_tests() {
  [ "$#" = 1 ] || usage
  local selection="$1" item project classes filter c results status=0 args
  if [ "$selection" = all ]; then
    echo "== every test project, whole"
    dotnet test --no-build --no-restore -c Release
    return
  fi
  [ -n "$selection" ] || { echo "dotnet-tests: an empty selection" >&2; return 1; }
  for item in $selection; do
    if ! [[ "$item" =~ ^tests/[A-Za-z0-9_.]+(:[A-Za-z0-9_.,]+)?$ ]]; then
      echo "dotnet-tests: cannot read the item $item" >&2; return 1
    fi
  done
  for item in $selection; do
    project="${item%%:*}" classes=""
    case "$item" in *:*) classes="${item#*:}" ;; esac
    args=("$project")
    if [ -n "$classes" ]; then
      filter=""
      for c in ${classes//,/ }; do filter="$filter|FullyQualifiedName~$c.|FullyQualifiedName~$c+"; done
      results="$(mktemp -d)"
      args+=(--filter "${filter#|}" --logger "trx;LogFileName=tests.trx" --results-directory "$results")
      echo "== $project, the classes ${classes//,/ }"
    else
      echo "== $project, whole"
    fi
    dotnet test --no-build --no-restore -c Release "${args[@]}" || status=1
    [ -n "$classes" ] || continue
    # One grep on the files, never a pipe into grep -q: that stops at its first match, and under
    # pipefail the grep it leaves writing, killed by SIGPIPE, fails the pipe though the class ran.
    for c in ${classes//,/ }; do
      if ! grep -qE "className=\"$c(\+[^\"]*)?\"" "$results"/*.trx 2> /dev/null; then
        echo "dotnet-tests: no test of $c ran in $project" >&2
        status=1
      fi
    done
    rm -rf "$results"
  done
  return "$status"
}

# --- parts -------------------------------------------------------------------------------------
# read_part <i>/<n>: sets part and parts, or exits 2.
read_part() {
  case "$1" in
    [1-9]/[1-9] | [1-9]/[1-9][0-9] | [1-9][0-9]/[1-9][0-9]) ;;
    *) echo "dotnet-tests: cannot read the part '$1', as <i>/<n>" >&2; exit 2 ;;
  esac
  part="${1%/*}" parts="${1#*/}"
  [ "$part" -le "$parts" ] || { echo "dotnet-tests: there is no part $1" >&2; exit 2; }
}

# divide <i>/<n>: reads "<weight> <project> <class>" lines and prints the "<project> <class>"
# lines of part i of n. The heaviest class first, each to the part that holds the least weight so
# far, the first such part on a tie. The list is sorted before it is divided, so every part, each
# in a job of its own, divides it the same way whatever order it came in.
divide() {
  [ "$#" = 1 ] || usage
  read_part "$1"
  LC_ALL=C sort -k1,1nr -k2,2 -k3,3 | awk -v part="$part" -v parts="$parts" '
    NF == 3 {
      best = 1
      for (p = 2; p <= parts; p++) if (load[p] < load[best]) best = p
      load[best] += $1
      if (best == part) print $2, $3
    }'
}

# listed <project folder>: "<weight> <project> <class>" for each class of the project's built
# test program, the number of its test methods as the weight, as the program lists them itself,
# so a new class is always in one part. A nested class runs with the class it is in, since the
# filter on a class's name picks both. Fails when the program was not built, cannot list, or lists
# no test.
listed() {
  local project="$1" name dll out
  name="${project##*/}"
  dll="$(ls "$project"/bin/Release/*/"$name.dll" 2> /dev/null)"
  if [ -z "$dll" ] || [ "$(wc -l <<< "$dll")" != 1 ]; then
    echo "dotnet-tests: $project is not built, as $project/bin/Release/<framework>/$name.dll" >&2
    return 1
  fi
  out="$(dotnet "$dll" -list methods)" || { echo "dotnet-tests: $name.dll could not list its tests" >&2; return 1; }
  out="$(grep -E '^[A-Za-z_][A-Za-z0-9_+]*(\.[A-Za-z0-9_+]+)+$' <<< "$out" | sed -E 's/\.[^.]*$//; s/\+.*$//' | LC_ALL=C sort | uniq -c)"
  [ -n "$out" ] || { echo "dotnet-tests: $name.dll lists no test" >&2; return 1; }
  awk -v p="$project" '{ print $1, p, $2 }' <<< "$out"
}

# units <selection>: "<weight> <project> <class>" for every class the selection runs: every class
# a whole project's program lists, and the classes picked by name with the weight it lists for
# them, 1 for a class it does not list, which the run then fails on.
units() {
  local item project classes list c w
  for item in $1; do
    project="${item%%:*}" classes=""
    case "$item" in *:*) classes="${item#*:}" ;; esac
    list="$(listed "$project")" || return 1
    if [ -z "$classes" ]; then
      printf '%s\n' "$list"
      continue
    fi
    for c in ${classes//,/ }; do
      w="$(awk -v c="$c" '$3 == c { print $1 }' <<< "$list")"
      echo "${w:-1} $project $c"
    done
  done
}

# run_part <i>/<n> <selection>: the part's share of the selection, by class, one item per project.
run_part() {
  local selection="$2" units_ chosen
  read_part "$1"
  if [ "$parts" = 1 ]; then run_tests "$selection"; return; fi
  if [ "$selection" = all ]; then selection="$(test_projects "$(service_dir)")"; fi
  units_="$(units "$selection")" || return 1
  chosen="$(printf '%s\n' "$units_" | divide "$1" |
    awk '{ if (!($1 in cls)) order[++n] = $1; cls[$1] = cls[$1] (cls[$1] == "" ? "" : ",") $2 }
      END { for (i = 1; i <= n; i++) printf "%s%s:%s", (i > 1 ? " " : ""), order[i], cls[order[i]] }')"
  if [ -z "$chosen" ]; then
    echo "== part $1: no class falls in it, the selection has fewer classes than parts"
    return 0
  fi
  echo "== part $1 of the selection"
  run_tests "$chosen"
}

# service_dir: the service's folder, relative to the root, for `run`, which runs from it.
service_dir() {
  local here_
  here_="$(pwd -P)"
  echo "${here_#"$root"/}"
}

case "${1:-}" in
  pick) shift; pick "$@" ;;
  run)
    shift
    if [ "${1:-}" = --part ]; then
      [ "$#" = 3 ] || usage
      run_part "$2" "$3"
    else
      run_tests "$@"
    fi
    ;;
  divide) shift; divide "$@" ;;
  *) usage ;;
esac
