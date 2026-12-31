#!/usr/bin/env bash
# Tests for e2e-scope.sh, against the real manifest and e2e/tests/ of this repository, so a service
# whose e2e globs stop matching any file fails here. Run: bash scripts/dev/e2e-scope.test.sh
set -uo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
pass=0 fail=0
check() { # name, condition result
  if [ "$2" = 0 ]; then pass=$((pass + 1)); echo "ok   $1"; else fail=$((fail + 1)); echo "FAIL $1"; fi
}
# scope <path>...: what the script prints for these paths, as one space separated line.
scope() { printf '%s\n' "$@" | bash "$here/e2e-scope.sh" | tr '\n' ' ' | sed 's/ $//'; }
has() { case " $1 " in *" $2 "*) return 0 ;; esac; return 1; }

out="$(scope e2e/tests/test_registration.py)"
check "a changed test file is run by itself" $([ "$out" = tests/test_registration.py ]; echo $?)

out="$(scope devflow/src/DevFlow/Program.cs)"
check "a service's change runs its own files and the shared ones" \
  $(has "$out" tests/test_devflow.py && has "$out" tests/test_devflow_look.py && has "$out" tests/test_look.py \
    && has "$out" tests/test_front_page.py && ! has "$out" tests/test_review.py && ! has "$out" all; echo $?)

out="$(scope devflow/src/DevFlow.Worker/Program.cs devflow/tests/DevFlow.Tests/Support.cs e2e/tests/test_registration.py)"
check "the worker and C# tests add no file, beside a changed test" $([ "$out" = tests/test_registration.py ]; echo $?)
out="$(scope devflow/web/src/sections.ts)"
check "a service's frontend runs its service's files" $(has "$out" tests/test_devflow.py && ! has "$out" all; echo $?)

out="$(scope Brain/src/brain/app.py review/src/Review/Program.cs)"
check "two services run both services' files, each once" \
  $(has "$out" tests/test_brain.py && has "$out" tests/test_memory_activity.py && has "$out" tests/test_review_study.py \
    && [ "$(tr ' ' '\n' <<<"$out" | sort | uniq -d)" = "" ]; echo $?)

out="$(scope devflow/src/DevFlow/Program.cs e2e/tests/test_registration.py)"
check "a changed test file is added to the service's files" \
  $(has "$out" tests/test_registration.py && has "$out" tests/test_devflow.py; echo $?)

for path in Core/src/main.rs e2e/conftest.py e2e/look.py design/tokens.css contracts/x.json contracts/token/token.jwt \
  contracts/display/x.json newthing/x.txt .github/workflows/ci.yml infra/Caddyfile \
  libs/python/x/y.py .github/workflows/e2e.yml infra/services.json; do
  out="$(scope "$path")"
  [ "$out" = all ] || { echo "     $path gave: $out"; bad=1; }
done
check "the core, e2e's own helpers and what every page shares run the whole suite" $([ "${bad:-0}" = 0 ]; echo $?)

out="$(scope devflow/src/DevFlow/Program.cs Core/src/main.rs)"
check "all wins over any list" $([ "$out" = all ]; echo $?)

out="$(scope High-level/docs/agent-workflow.md Brain/docs/x.md design/reference/a.html scripts/deploy/release.sh)"
check "paths that do not reach e2e print nothing" $([ -z "$out" ]; echo $?)

out="$(scope e2e/tests/test_gone.py)"
check "a deleted test file is left out" $([ -z "$out" ]; echo $?)

out="$(printf '' | bash "$here/e2e-scope.sh")"; rc=$?
check "no paths print nothing and exit 0" $([ "$rc" = 0 ] && [ -z "$out" ]; echo $?)

# Every glob a service declares matches at least one file, or a rename would silently drop its tests.
missing=""
while IFS= read -r glob; do
  [ -n "$glob" ] || continue
  # shellcheck disable=SC2086
  ls $here/../../e2e/$glob > /dev/null 2>&1 || missing="$missing $glob"
done < <(jq -r '.services[] | .e2e // empty | .[]' "$here/../../infra/services.json")
check "every service's e2e glob matches a file" $([ -z "$missing" ] || echo "     no file:$missing" >&2; [ -z "$missing" ]; echo $?)


# A contract's folder picks the files of the services that read it and the shared ones, not the
# whole suite; token/ and display/ reach the core, which every test signs in through.
out="$(scope contracts/brain/openapi.json)"
check "the brain's contract picks the brain's and Review's files and the shared ones" \
  $(has "$out" tests/test_brain.py && has "$out" tests/test_memory_activity.py && has "$out" tests/test_review.py \
    && has "$out" tests/test_look.py && ! has "$out" tests/test_devflow.py && ! has "$out" all; echo $?)
out="$(scope contracts/review/openapi.json)"
check "Review's contract picks Review's files and the shared ones" \
  $(has "$out" tests/test_review.py && has "$out" tests/test_front_page.py && ! has "$out" tests/test_brain.py \
    && ! has "$out" tests/test_devflow.py && ! has "$out" all; echo $?)
out="$(scope contracts/devflow/openapi.json)"
check "Dev flow's contract picks Dev flow's files and the shared ones" \
  $(has "$out" tests/test_devflow.py && has "$out" tests/test_look.py && ! has "$out" tests/test_review.py \
    && ! has "$out" all; echo $?)
out="$(scope contracts/github/pull.json docs/README.md .claude/settings.json .github/workflows/core.yml)"
check "what does not reach e2e picks nothing" $([ -z "$out" ]; echo $?)

# .devflow/: no browser test in CI, the whole suite on a worker, where everything runs.
out="$(scope .devflow/check.sh)"
check ".devflow/ picks nothing in CI" $([ -z "$out" ]; echo $?)
out="$(printf '.devflow/check.sh\n' | bash "$here/e2e-scope.sh" --worker)"
check ".devflow/ picks the whole suite on a worker" $([ "$out" = all ]; echo $?)
out="$(printf 'devflow/web/src/x.tsx\n' | bash "$here/e2e-scope.sh" --worker | tr '\n' ' ')"
check "--worker picks a page's files as CI does" $(has "$out" tests/test_devflow.py && ! has "$out" all; echo $?)
printf 'x\n' | bash "$here/e2e-scope.sh" --nope > /dev/null 2>&1; rc=$?
check "an unknown flag is a usage error" $([ "$rc" = 2 ]; echo $?)

# A page's change runs the tests that photograph it, since Dev flow shows those pictures (#615):
# for each service with a web/, every browser test file that calls capture( is picked when it is
# the service's own, by its manifest's e2e globs, or when it opens the service's page, by going to
# its route or naming it as a page. The second is found here apart from the script, by a pattern of
# its own, so a test that opens the page from another file, as test_nav.py does, cannot slip by.
root="$(cd "$here/../.." && pwd -P)"
bad=""
while read -r dir name; do
  [ -d "$root/$dir/web" ] || continue
  out="$(scope "$dir/web/src/x.tsx")"
  [ "$out" = all ] && continue
  files=""
  for glob in $(jq -r --arg n "$name" '.services[] | select(.name == $n) | .e2e // empty | .[]' "$root/infra/services.json") \
    tests/test_look.py tests/test_front_page.py; do
    for f in "$root"/e2e/$glob; do
      [ -f "$f" ] && grep -q 'capture(' "$f" && files="$files ${f#"$root"/e2e/}"
    done
  done
  [ -n "$files" ] || bad="$bad"$'\n'"     $dir: no file of the service calls capture("
  for f in "$root"/e2e/tests/*.py; do
    grep -q 'capture(' "$f" || continue
    grep -qE "goto\(f?[\"']/$name[\"'/?]|[\"']/$name[\"']" "$f" && files="$files ${f#"$root"/e2e/}"
  done
  for f in $files; do has "$out" "$f" || bad="$bad"$'\n'"     $dir/web/: $f is not picked"; done
done < <(jq -r '.services[] | "\(.dir) \(.name)"' "$root/infra/services.json")
check "a page's change runs the tests that photograph it" $([ -z "$bad" ] || echo "$bad" >&2; [ -z "$bad" ]; echo $?)

# The shell's tests open every service's page and photograph Dev flow's, so a page picks them.
out="$(scope devflow/web/src/x.tsx)"
check "Dev flow's page picks the shell's tests" $(has "$out" tests/test_nav.py && ! has "$out" all; echo $?)
out="$(scope review/web/src/x.tsx)"
check "Review's page picks the shell's tests and those that open it" \
  $(has "$out" tests/test_nav.py && has "$out" tests/test_review_study.py && has "$out" tests/test_devflow.py \
    && ! has "$out" all; echo $?)
# A service's code, not its page, keeps to its own files and the shared ones.
out="$(scope review/src/Review/Program.cs)"
check "a service's code leaves out the files that only open its page" \
  $(has "$out" tests/test_review.py && ! has "$out" tests/test_devflow.py && ! has "$out" all; echo $?)
echo "$pass passed, $fail failed"
[ "$fail" = 0 ]
