#!/usr/bin/env bash
# Offline tests for verdict.sh. A fake `gh` on PATH prints canned PR comments, one JSON array per page as
# `gh --paginate` does, and logs every call, so no test touches GitHub. Run: bash scripts/agent/verdict.test.sh
set -uo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
mkdir "$tmp/bin" "$tmp/data"

# Prints every file in $FAKE_DATA/page-* in name order; FAKE_FAILS=<n> makes it fail with exit code n.
cat > "$tmp/bin/gh" <<'FAKE'
#!/usr/bin/env bash
echo "$*" >> "$FAKE_GH_LOG"
if [ "${FAKE_FAILS:-0}" != 0 ]; then echo "HTTP 502: Bad Gateway" >&2; exit "$FAKE_FAILS"; fi
case "$*" in
  "api repos/Adamniels/Personal-platform/issues/7/comments --paginate")
    for page in "$FAKE_DATA"/page-*; do [ -f "$page" ] && cat "$page"; done; true ;;
  *) echo "unexpected gh call: $*" >&2; exit 9 ;;
esac
FAKE
chmod +x "$tmp/bin/gh"
export PATH="$tmp/bin:$PATH" FAKE_GH_LOG="$tmp/log" FAKE_DATA="$tmp/data"
# Never reach the real, logged-in gh: if the fake is not first on PATH, stop before any test runs.
[ "$(command -v gh)" = "$tmp/bin/gh" ] || { echo "the fake gh is not first on PATH" >&2; exit 1; }

pass=0 fail=0
check() { # name, condition result
  if [ "$2" = 0 ]; then pass=$((pass + 1)); echo "ok   $1"; else fail=$((fail + 1)); echo "FAIL $1"; fi
}

A=aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa
B=bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb
C=0123456789abcdef0123456789abcdef01234567
BOT=mac-mini-agent
id=0

# reset: no comments at all.
reset() { rm -f "$FAKE_DATA"/page-*; id=0; }
# comment <author> <created_at> <body> [page] [updated_at]: appends a comment to page 1 (or the page given),
# never edited unless updated_at is given.
comment() {
  local page="$FAKE_DATA/page-${4:-1}"
  id=$((id + 1))
  [ -f "$page" ] || echo '[]' > "$page"
  jq -c --arg u "$1" --arg t "$2" --arg b "$3" --argjson id "$id" --arg up "${5:-$2}" \
    '. + [{id: $id, user: {login: $u}, created_at: $t, updated_at: $up, body: $b}]' "$page" > "$page.new" \
    && mv "$page.new" "$page"
}
marker() { printf '<!-- verdict: %s sha=%s -->' "$1" "$2"; }
run() { : > "$FAKE_GH_LOG"; out="$(bash "$here/verdict.sh" "$@" 2>"$tmp/err")"; code=$?; err="$(cat "$tmp/err")"; }

t1=2026-11-01T10:00:00Z t2=2026-11-01T11:00:00Z t3=2026-11-01T12:00:00Z t4=2026-11-01T13:00:00Z

# Usage.
run; [ "$code" = 2 ] && [ -z "$out" ] && [ ! -s "$FAKE_GH_LOG" ]
check "no PR number is a usage error" $?
run abc; [ "$code" = 2 ] && [ ! -s "$FAKE_GH_LOG" ]
check "a non-numeric PR number is a usage error" $?

# No verdict.
reset
run 7; [ "$code" = 0 ] && [ "$out" = "none 0 0 -" ]
check "no comments give none 0 0 -" $?
comment someone "$t1" "looks fine"
run 7; [ "$out" = "none 0 0 -" ]
check "comments without a marker give none" $?

# Newest marker wins.
reset
comment $BOT "$t1" "$(marker approve $A)"
comment $BOT "$t2" "$(marker changes $B)"
run 7; [ "$code" = 0 ] && [ "$out" = "changes $B 1 $t2" ]
check "the newest marker wins (changes after approve)" $?
reset
comment $BOT "$t1" "$(marker changes $A)"
comment $BOT "$t2" "$(marker approve $B)"
run 7; [ "$out" = "approve $B 1 $t2" ]
check "the newest marker wins (approve after changes)" $?
reset
comment $BOT "$t2" "$(marker approve $B)"
comment $BOT "$t1" "$(marker changes $A)"
run 7; [ "$out" = "approve $B 1 $t2" ]
check "newest is by created_at, not by position" $?

# A marker followed by review text on later lines counts.
reset
comment $BOT "$t1" "$(marker approve $C)
## Review

All good."
run 7; [ "$out" = "approve $C 0 $t1" ]
check "a marker on the first line with text below counts" $?

# Malformed markers are ignored; the older valid one stays the verdict.
for bad in \
  "<!-- verdict: approved sha=$A -->" \
  "<!-- verdict: Approve sha=$A -->" \
  "<!-- verdict: approve sha=${A%a} -->" \
  "<!-- verdict: approve sha=${A}a -->" \
  "<!-- verdict: approve sha=AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA -->" \
  "<!-- verdict: approve sha=gggggggggggggggggggggggggggggggggggggggg -->" \
  "<!-- verdict: approve  sha=$A -->" \
  "<!-- verdict: approve sha=$A --> trailing" \
  " <!-- verdict: approve sha=$A -->" \
  "<!-- verdict: approve sha=$A -->$(printf '\r')" \
  "<!-- verdict: approve sha=$A" \
  "verdict: approve sha=$A"; do
  reset
  comment $BOT "$t1" "$(marker changes $B)"
  comment $BOT "$t2" "$bad"
  run 7; [ "$out" = "changes $B 1 $t1" ]
  check "a malformed marker is ignored: $bad" $?
done

# A marker on line 2, such as a quoting reply, is ignored.
reset
comment $BOT "$t1" "$(marker changes $B)"
comment $BOT "$t2" "> quoting the review
$(marker approve $A)"
run 7; [ "$out" = "changes $B 1 $t1" ]
check "a marker on line 2 is ignored" $?
reset
comment $BOT "$t1" "
$(marker approve $A)"
run 7; [ "$out" = "none 0 0 -" ]
check "a marker after an empty first line is ignored" $?

# Markers from anyone else are ignored, the owner included.
reset
comment $BOT "$t1" "$(marker changes $B)"
comment Adamniels "$t2" "$(marker approve $A)"
comment someone "$t3" "$(marker approve $A)"
run 7; [ "$out" = "changes $B 1 $t1" ]
check "a marker from another author is ignored" $?
reset
comment Adamniels "$t1" "$(marker changes $A)"
comment someone "$t2" "$(marker changes $A)"
run 7; [ "$out" = "none 0 0 -" ]
check "changes markers from other authors are not counted" $?

# The changes count counts every changes marker, whatever its sha, and only valid ones.
reset
comment $BOT "$t1" "$(marker changes $A)"
comment $BOT "$t2" "$(marker changes $B)"
comment $BOT "$t3" "$(marker changes $A)"
comment $BOT "$t3" "<!-- verdict: changes sha=short -->"
comment $BOT "$t4" "$(marker approve $C)"
run 7; [ "$out" = "approve $C 3 $t4" ]
check "the changes count counts all valid changes markers" $?

# An edited marker comment never counts, neither as the verdict nor in the changes count.
reset
comment $BOT "$t1" "$(marker changes $B)"
comment $BOT "$t2" "$(marker approve $A)" 1 "$t3"
run 7; [ "$out" = "changes $B 1 $t1" ]
check "an edited approve marker is ignored" $?
reset
comment $BOT "$t1" "$(marker changes $B)" 1 "$t2"
comment $BOT "$t2" "$(marker approve $A)"
run 7; [ "$out" = "approve $A 0 $t2" ]
check "an edited changes marker is not counted" $?
reset
jq -n -c --arg b "$(marker approve $A)" '[{id: 1, user: {login: "mac-mini-agent"}, created_at: "2026-11-01T10:00:00Z", body: $b}]' \
  > "$FAKE_DATA/page-1"
run 7; [ "$out" = "none 0 0 -" ]
check "a marker comment without updated_at is ignored" $?

# Pages from --paginate are joined.
reset
comment $BOT "$t1" "$(marker changes $A)" 1
comment $BOT "$t2" "$(marker changes $B)" 2
comment someone "$t3" "hello" 2
run 7; [ "$out" = "changes $B 2 $t2" ]
check "comments on every page are read" $?

# The call is the comments endpoint of the PR, paginated.
grep -qx "api repos/Adamniels/Personal-platform/issues/7/comments --paginate" "$FAKE_GH_LOG"
check "reads the PR's comments with --paginate" $?

# A GitHub error exits 1 and prints nothing on stdout.
reset
comment $BOT "$t1" "$(marker approve $A)"
FAKE_FAILS=1 run 7; [ "$code" = 1 ] && [ -z "$out" ] && [ -n "$err" ]
check "a GitHub error exits 1 with nothing on stdout" $?
FAKE_FAILS=4 run 7; [ "$code" = 1 ] && [ -z "$out" ] && [ -n "$err" ]
check "any gh failure exit code becomes exit 1" $?
echo 'not json' > "$FAKE_DATA/page-9"
run 7; [ "$code" = 1 ] && [ -z "$out" ]
check "an unreadable response exits 1 with nothing on stdout" $?

# --- Carrying an approve to the head --------------------------------------------------------------------------
# A real repository with a bare origin, seen only through this config. The approved commit is $B1 on branch 7-x;
# main moves on with $M2 and $M3, which touch another file, and $MC, which changes the line $B1 changes.
printf '[init]\n\tdefaultBranch = main\n[user]\n\tname = t\n\temail = t@example.com\n[commit]\n\tgpgsign = false\n' > "$tmp/gitconfig"
export GIT_CONFIG_NOSYSTEM=1 GIT_CONFIG_GLOBAL="$tmp/gitconfig"
repo="$tmp/repo"
git init -q --bare -b main "$tmp/origin.git"
git init -q -b main "$repo"
git -C "$repo" remote add origin "$tmp/origin.git"
in_repo() { git -C "$repo" "$@"; }
commit_file() { # <file> <content> <message>: commits on the current branch and prints the sha
  printf '%s\n' "$2" > "$repo/$1"; in_repo add "$1"; in_repo commit -q -m "$3"; in_repo rev-parse HEAD
}
commit_file shared "one" base > /dev/null
in_repo switch -q -c 7-x
B1="$(commit_file shared "branch" "the slice")"
in_repo switch -q main
M2="$(commit_file other "two" "main moves")"
M3="$(commit_file other2 "three" "main moves again")"
in_repo push -q origin main 7-x
in_repo switch -q -c side "$M2~1"
SIDE="$(commit_file side "side" "a commit main never had")"
in_repo switch -q -c conflicting "$M3"
MC="$(commit_file shared "main's own" "main changes the same line")"
in_repo switch -q main
in_repo merge -q --ff-only "$MC"
in_repo push -q origin main
# merged <first> <second> [tree]: a merge commit of the two, with the tree git merge-tree gives, or the one given.
merged() {
  local tree="${3:-}"
  [ -n "$tree" ] || tree="$(in_repo merge-tree --write-tree "$1" "$2" | head -n1)"
  in_repo commit-tree "$tree" -p "$1" -p "$2" -m "Merge main into 7-x"
}
CLEAN1="$(merged "$B1" "$M2")"
CLEAN2="$(merged "$CLEAN1" "$M3")"
# The clean merge's tree with one more file in it: what an edited merge looks like.
EXTRA_BLOB="$(printf 'slipped in\n' | in_repo hash-object -w --stdin)"
EDITED_TREE="$( { in_repo ls-tree "$CLEAN1"; printf '100644 blob %s\tslipped\n' "$EXTRA_BLOB"; } | in_repo mktree)"
EDITED="$(merged "$B1" "$M2" "$EDITED_TREE")"
OFF_MAIN="$(merged "$B1" "$SIDE")"
# A conflicted merge resolved by hand: the branch's tree on top of both parents.
CONFLICTED="$(merged "$B1" "$MC" "$(in_repo rev-parse "$B1^{tree}")")"
in_repo switch -q 7-x
ONE_PARENT="$(commit_file shared "branch, later" "a fix after the approve")"
in_repo switch -q main
UNREVIEWED_MERGE="$(merged "$ONE_PARENT" "$M2")"
# carry <head> [approved]: the verdict line for an approve of $B1, or of the commit given, asked about that head,
# from inside the repository.
carry() { reset; comment $BOT "$t1" "$(marker approve "${2:-$B1}")"; (cd "$repo" && run 7 "$1"; printf '%s\n%s\n' "$code" "$out") > "$tmp/carry"
  code="$(sed -n 1p "$tmp/carry")"; out="$(sed -n 2p "$tmp/carry")"; }

carry "$CLEAN1"; [ "$code" = 0 ] && [ "$out" = "approve $CLEAN1 0 $t1" ]
check "an approve carries to a clean merge of main into the approved commit" $?
carry "$CLEAN2"; [ "$code" = 0 ] && [ "$out" = "approve $CLEAN2 0 $t1" ]
check "an approve carries through two clean merges of main in a row" $?
carry "$EDITED"; [ "$code" = 0 ] && [ "$out" = "approve $B1 0 $t1" ]
check "a merge whose tree differs from git merge-tree's, an edited merge, carries nothing" $?
carry "$OFF_MAIN"; [ "$code" = 0 ] && [ "$out" = "approve $B1 0 $t1" ]
check "a merge whose second parent is not on main carries nothing" $?
carry "$CONFLICTED"; [ "$code" = 0 ] && [ "$out" = "approve $B1 0 $t1" ]
check "a merge with conflicts carries nothing" $?
carry "$ONE_PARENT"; [ "$code" = 0 ] && [ "$out" = "approve $B1 0 $t1" ]
check "a commit with one parent after the approved one carries nothing" $?
carry "$UNREVIEWED_MERGE"; [ "$code" = 0 ] && [ "$out" = "approve $B1 0 $t1" ]
check "a clean merge on top of a commit the reviewer has not seen carries nothing" $?
carry "$B1"; [ "$code" = 0 ] && [ "$out" = "approve $B1 0 $t1" ]
check "an approve for the head itself is printed as it is" $?
reset; comment $BOT "$t1" "$(marker changes "$B1")"
(cd "$repo" && run 7 "$CLEAN1"; echo "$out") > "$tmp/carry"; [ "$(cat "$tmp/carry")" = "changes $B1 1 $t1" ]
check "a changes verdict never carries" $?
(cd "$repo" && run 7 "${CLEAN1%?}"; echo "$code $out") > "$tmp/carry"; [ "$(cat "$tmp/carry")" = "2 " ]
check "a head that is not a 40 character sha is a usage error" $?

# A head the clone does not have yet is fetched from the pull request's ref, and main from origin when the local
# copy is behind: in another clone the approved commit $R1 is made from main's tip, main moves on, and the merge
# is pushed, as the runner pushes it. The clone here has none of the three.
other="$tmp/other"; git clone -q "$tmp/origin.git" "$other"
git -C "$other" switch -q -c 8-y origin/main
printf 'r\n' > "$other/r"; git -C "$other" add r; git -C "$other" commit -q -m "another slice"
R1="$(git -C "$other" rev-parse HEAD)"
git -C "$other" switch -q main
printf 'four\n' > "$other/other3"; git -C "$other" add other3; git -C "$other" commit -q -m "main moves elsewhere"
M4="$(git -C "$other" rev-parse HEAD)"; git -C "$other" push -q origin main
REMOTE_MERGE="$(git -C "$other" commit-tree "$(git -C "$other" merge-tree --write-tree "$R1" "$M4" | head -n1)" -p "$R1" -p "$M4" -m "Merge main into 8-y")"
git -C "$other" push -q origin "$REMOTE_MERGE:refs/pull/7/head"
! in_repo cat-file -e "$REMOTE_MERGE" 2> /dev/null && ! in_repo cat-file -e "$R1" 2> /dev/null \
  && ! in_repo merge-base --is-ancestor "$M4" refs/remotes/origin/main 2> /dev/null
check "(the clone has neither the pushed merge nor main's new tip before the run)" $?
carry "$REMOTE_MERGE" "$R1"; [ "$code" = 0 ] && [ "$out" = "approve $REMOTE_MERGE 0 $t1" ]
check "a head the clone lacks is fetched from the pull request, and main from origin" $?
carry 1234567890123456789012345678901234567890; [ "$code" = 1 ] && [ -z "$out" ]
check "a head that cannot be read from git is an error, never a verdict" $?

echo "$pass passed, $fail failed"
[ "$fail" = 0 ]
